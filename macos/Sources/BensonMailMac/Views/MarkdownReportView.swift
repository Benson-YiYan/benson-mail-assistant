import SwiftUI
import WebKit
import CryptoKit
private typealias MarkdownState<Value> = SwiftUI.State<Value>

/// A local-only Markdown document. Raw HTML is escaped and remote resources are blocked.
enum MarkdownDocument {
    private static let renderedCache: NSCache<NSString, NSString> = {
        let cache = NSCache<NSString, NSString>()
        cache.countLimit = 32
        cache.totalCostLimit = 4 * 1024 * 1024
        return cache
    }()

    private static func cacheKey(_ markdown: String, mode: String) -> NSString {
        SHA256.hash(data: Data((mode + "\0" + markdown).utf8))
            .map { String(format: "%02x", $0) }.joined() as NSString
    }

    static func cached(_ markdown: String, mode: String) -> String? {
        renderedCache.object(forKey: cacheKey(markdown, mode: mode)) as String?
    }

    static func prepareReports(_ reports: [Report]) {
        let markdown = reports.filter { $0.url.pathExtension.lowercased() == "md" }.map(\.text)
        _ = try? renderBatch(markdown)
        for report in reports where report.url.pathExtension.lowercased() != "md" {
            _ = try? render(report.text, mode: "plain")
        }
    }

    static func render(_ markdown: String, mode: String = "markdown") throws -> String {
        if mode == "markdown" { return try renderBatch([markdown])[0] }
        let key = cacheKey(markdown, mode: mode)
        if let cached = renderedCache.object(forKey: key) { return cached as String }
        let bytes = try runRenderer(arguments: ["--render-markdown", mode], input: Data(markdown.utf8))
        guard let fragment = String(data: bytes, encoding: .utf8) else { throw renderFailure() }
        let rendered = html(fragment)
        renderedCache.setObject(rendered as NSString, forKey: key, cost: rendered.utf8.count)
        return rendered
    }

    static func renderBatch(_ markdown: [String]) throws -> [String] {
        var documents = [String?](repeating: nil, count: markdown.count)
        var missing: [Int] = []
        for index in markdown.indices {
            if let cached = renderedCache.object(forKey: cacheKey(markdown[index], mode: "markdown")) {
                documents[index] = cached as String
            } else {
                missing.append(index)
            }
        }
        if !missing.isEmpty {
            let input = try JSONEncoder().encode(missing.map { markdown[$0] })
            let bytes = try runRenderer(arguments: ["--render-markdown-batch"], input: input)
            let fragments = try JSONDecoder().decode([String].self, from: bytes)
            guard fragments.count == missing.count else { throw renderFailure() }
            for (index, fragment) in zip(missing, fragments) {
                let rendered = html(fragment)
                documents[index] = rendered
                renderedCache.setObject(rendered as NSString, forKey: cacheKey(markdown[index], mode: "markdown"), cost: rendered.utf8.count)
            }
        }
        return try documents.map {
            guard let document = $0 else { throw renderFailure() }
            return document
        }
    }

    private static func renderFailure() -> NSError {
        NSError(domain: "BensonMail.Markdown", code: 1, userInfo: [NSLocalizedDescriptionKey: "Markdown 排版失败，原文仍可复制或打开。"])
    }

    private static func runRenderer(arguments: [String], input: Data) throws -> Data {
        let process = Process(), output = Pipe()
        // A regular input file avoids pipe deadlock when a large batch produces
        // output before its complete request has been written.
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("MailAssistant-Render-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        defer { try? FileManager.default.removeItem(at: directory) }
        let file = directory.appendingPathComponent("input.json")
        try input.write(to: file)
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        process.executableURL = ServiceInstaller.worker
        process.arguments = arguments
        process.standardInput = handle
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        try process.run()
        let bytes = output.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { throw renderFailure() }
        return bytes
    }
    static func html(_ fragment: String) -> String {
        """
        <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
        <style>:root{color-scheme:light dark}body{font:14px -apple-system,BlinkMacSystemFont,sans-serif;line-height:1.65;margin:0 8px 24px 0;overflow-wrap:anywhere;color:CanvasText;background:Canvas}h1,h2,h3,h4{line-height:1.35;margin:1.3em 0 .6em}h1{font-size:24px}h2{font-size:20px}h3{font-size:17px}p{margin:.7em 0}li{margin:.25em 0}blockquote{margin:.7em 0;padding:6px 12px;border-left:3px solid #888;background:color-mix(in srgb,CanvasText 5%,Canvas)}pre{padding:12px;white-space:pre-wrap;background:color-mix(in srgb,CanvasText 7%,Canvas);border-radius:7px}code{font-family:ui-monospace,monospace;font-size:.92em}table{border-collapse:collapse;width:100%}td,th{border:1px solid #8886;padding:7px;text-align:left}th{background:color-mix(in srgb,CanvasText 7%,Canvas)}a{color:LinkText}hr{border:0;border-top:1px solid #8886}</style></head><body>\(fragment)</body></html>
        """
    }
}

struct MarkdownReportView: View {
    @ObservedObject private var language = AppLanguage.shared
    let text: String
    var mode = "markdown"
    @MarkdownState private var html = ""
    @MarkdownState private var error = ""
    @MarkdownState private var renderedInput = ""
    @MarkdownState private var displayedHTML = ""
    private var inputIdentity: String { mode + "\0" + text }
    private var currentHTML: String {
        MarkdownDocument.cached(text, mode: mode) ?? (renderedInput == inputIdentity ? html : "")
    }
    private var ready: Bool { !currentHTML.isEmpty && displayedHTML == currentHTML }
    var body: some View {
        // Keep the native renderer mounted through loading and errors. Changing a
        // transparent Group's child inside VSplitView can recreate the split item,
        // restart this task and endlessly alternate between loading and content.
        ZStack(alignment: .topLeading) {
            NativeMarkdownView(html: currentHTML, replacesBody: true, onRendered: { displayedHTML = $0 })
                .opacity(ready ? 1 : 0)
                .allowsHitTesting(ready)
                .accessibilityHidden(!ready)
            if renderedInput == inputIdentity && !error.isEmpty {
                ScrollView { VStack(alignment: .leading) { Text(T(error)).foregroundStyle(.secondary); Text(text).textSelection(.enabled) } }
            } else if !ready { ProgressView() }
        }.frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading).task(id: mode + "\0" + text) {
            html = ""; error = ""
            renderedInput = inputIdentity
            if let cached = MarkdownDocument.cached(text, mode: mode) {
                html = cached
                return
            }
            do {
                let rendered = try await Task.detached { try MarkdownDocument.render(text, mode: mode) }.value
                guard !Task.isCancelled else { return }
                html = rendered
            } catch {
                if !Task.isCancelled {
                    self.error = error.localizedDescription
                    ErrorPresentation.shared.show(self.error, recurringFailure: true)
                }
            }
        }
    }
}

/// One native scroll surface for the entire conversation, including streamed replies.
struct ConversationTranscriptView: View {
    @ObservedObject private var language = AppLanguage.shared
    let messages: [ReportChatMessage]
    let question: String
    let partial: String
    var pending = false
    var files: [String] = []
    var assistantName: String? = nil
    var welcomeText: String? = nil
    var totalMessages = 0
    var canLoadEarlier = true
    var onLoadEarlier: ((Int) async -> Bool)? = nil
    @MarkdownState private var html = ""
    @MarkdownState private var visibleCount = 60
    @MarkdownState private var renderedVisibleCount = 60
    @MarkdownState private var loadingEarlier = false
    private var visibleMessages: ArraySlice<ReportChatMessage> { messages.suffix(visibleCount) }
    private var revision: String {
        visibleMessages.map { $0.role + "\n" + $0.content + "\n" + $0.files.joined(separator: "\n") }.joined(separator: "\n\n") + question + partial + String(pending) + files.joined() + language.code + (assistantName ?? "") + (welcomeText ?? "")
    }
    var body: some View {
        VStack(spacing: 4) {
            if max(messages.count, totalMessages) > visibleCount {
                Button(MA("加载更早的消息", "Load earlier messages", "Cargar mensajes anteriores")) {
                    let nextCount = min(visibleCount + 60, max(messages.count, totalMessages))
                    if nextCount > messages.count, let onLoadEarlier {
                        loadingEarlier = true
                        Task {
                            defer { loadingEarlier = false }
                            if await onLoadEarlier(nextCount) { visibleCount = nextCount }
                        }
                    } else {
                        visibleCount = nextCount
                    }
                }
                .buttonStyle(.link)
                .disabled(loadingEarlier || !canLoadEarlier)
            }
            transcript
        }
    }
    private var transcript: some View {
        NativeMarkdownView(html: html, preservesScrollPosition: true, historyLimit: renderedVisibleCount)
            .task(id: revision) {
                do {
                    // Coalesce incoming chunks; completed messages reuse the bounded render cache.
                    try Task.checkCancellation()
                    let historyLimit = visibleCount
                    let rows = visibleMessages.map { ($0.role, $0.content, $0.files) } +
                        (!pending && question.isEmpty && partial.isEmpty ? [] : [("user", question, files), ("assistant", partial, [])])
                    let userLabel = Self.escape(T("你")), assistantLabel = Self.escape(assistantName ?? T("AI 助手"))
                    let welcome = Self.escape(welcomeText ?? T("可以针对这封邮件和附件继续提问，也可以添加文件。对话会自动保存。"))
                    let rendered = try await Task.detached {
                        var fragments: [String] = []
                        let documents = try MarkdownDocument.renderBatch(rows.map { $0.1 })
                        for ((role, content, files), document) in zip(rows, documents) {
                            let label = role == "user" ? userLabel : assistantLabel
                            let body = document.components(separatedBy: "<body>").last?.components(separatedBy: "</body>").first ?? Self.escape(content)
                            let side = role == "user" ? "user" : "assistant"
                            fragments.append("<div class='bubble-row " + side + "'><section class='bubble'><strong class='speaker'>" + label + "</strong>" + body +
                                files.map { "<p class='attachment'>" + Self.escape(URL(fileURLWithPath: $0).lastPathComponent) + "</p>" }.joined() + "</section></div>")
                        }
                        let style = """
                        <style>
                        html,body{background:transparent}
                        body{margin:8px 0 12px}
                        .bubble-row{display:flex;margin:8px 0;padding:0 6px}
                        .bubble-row.user{justify-content:flex-end}
                        .bubble{box-sizing:border-box;max-width:min(50%,600px);min-width:0;padding:10px 14px;border-radius:8px;background:rgba(0,0,0,.045);border:1px solid rgba(0,0,0,.055)}
                        .user .bubble{background:#e8f2ff;border-color:#c9e2ff}
                        .speaker{display:block;margin-bottom:5px;font-size:.82em;opacity:.65}
                        .attachment{font-size:.85em;opacity:.75}
                        .bubble p:first-of-type{margin-top:0}
                        .bubble p:last-child{margin-bottom:0}
                        .bubble pre,.bubble table{overflow:auto}
                        .bubble table{display:block}
                        @media (prefers-color-scheme:dark){
                            .bubble{background:rgba(255,255,255,.07);border-color:rgba(255,255,255,.05)}
                            .user .bubble{background:#203b59;border-color:#315576}
                        }
                        </style>
                        """
                        return MarkdownDocument.html(style + (fragments.isEmpty ? "<p>" + welcome + "</p>" : fragments.joined()))
                    }.value
                    guard !Task.isCancelled else { return }
                    renderedVisibleCount = historyLimit
                    html = rendered
                } catch is CancellationError {} catch {
                    if !Task.isCancelled {
                        html = MarkdownDocument.html("<pre>" + Self.escape(revision) + "</pre>")
                        ErrorPresentation.shared.show(error.localizedDescription, recurringFailure: true)
                    }
                }
            }
    }
    nonisolated private static func escape(_ text: String) -> String {
        text.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;")
    }
}

struct NativeMarkdownView: NSViewRepresentable {
    let html: String
    var preservesScrollPosition = false
    var historyLimit = 0
    var replacesBody = false
    var onRendered: ((String) -> Void)? = nil
    func makeCoordinator() -> Coordinator { Coordinator() }
    func makeNSView(context: Context) -> WKWebView {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.defaultWebpagePreferences.allowsContentJavaScript = false
        let view = WKWebView(frame: .zero, configuration: config)
        view.navigationDelegate = context.coordinator
        view.setValue(false, forKey: "drawsBackground")
        return view
    }
    func updateNSView(_ view: WKWebView, context: Context) {
        let coordinator = context.coordinator
        coordinator.onRendered = onRendered
        coordinator.replacesBody = replacesBody
        guard !html.isEmpty, coordinator.previous != html else { return }
        coordinator.previous = html
        coordinator.historyLimit = historyLimit
        if preservesScrollPosition || replacesBody {
            if coordinator.finished { coordinator.updateTranscript(view) }
            else if coordinator.loadCount == 0 {
                coordinator.loadCount = 1
                view.loadHTMLString(MarkdownDocument.html(""), baseURL: nil)
            }
        } else {
            coordinator.finished = false
            coordinator.navigation = view.loadHTMLString(html, baseURL: nil)
        }
    }
    final class Coordinator: NSObject, WKNavigationDelegate {
        var previous: String?
        var navigation: WKNavigation?
        var replacesBody = false
        var onRendered: ((String) -> Void)?
        var finished = false
        var loadCount = 0
        var failure = ""
        private var applied: String?
        var historyLimit = 0
        private var appliedHistoryLimit = 0
        private var updating = false

        func updateTranscript(_ view: WKWebView) {
            guard !updating, let next = previous, next != applied,
                  let start = next.range(of: "<body>"), let end = next.range(of: "</body>", options: .backwards),
                  start.upperBound <= end.lowerBound else { return }
            updating = true
            let limit = historyLimit
            let revealEarlier = replacesBody || (applied != nil && limit > appliedHistoryLimit)
            let body = String(next[start.upperBound..<end.lowerBound])
            Task { @MainActor [weak self, weak view] in
                guard let self, let view else { return }
                do {
                    _ = try await view.callAsyncJavaScript("""
                const y = window.scrollY;
                const follow = y + window.innerHeight >= document.documentElement.scrollHeight - 30;
                const template = document.createElement("template");
                template.innerHTML = body;
                let existing = document.body.firstChild;
                let next = template.content.firstChild;
                while (existing && next && existing.isEqualNode(next)) {
                    existing = existing.nextSibling;
                    next = next.nextSibling;
                }
                while (existing) {
                    const remaining = existing.nextSibling;
                    existing.remove();
                    existing = remaining;
                }
                while (next) {
                    const remaining = next.nextSibling;
                    document.body.append(next);
                    next = remaining;
                }
                window.scrollTo(0, revealEarlier ? 0 : follow ? document.documentElement.scrollHeight : y);
                """, arguments: ["body": body, "revealEarlier": revealEarlier], in: nil, contentWorld: .defaultClient)
                } catch {
                    self.failure = error.localizedDescription
                    ErrorPresentation.shared.show(error.localizedDescription, recurringFailure: true)
                }
                self.onRendered?(next)
                self.applied = next
                self.appliedHistoryLimit = limit
                self.updating = false
                self.updateTranscript(view)
            }
        }
        func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
            if loadCount == 0 {
                guard navigation === self.navigation else { return }
                if let previous { onRendered?(previous) }
            }
            finished = true
            if loadCount > 0 { updateTranscript(webView) }
        }
        func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
            failure = error.localizedDescription
            ErrorPresentation.shared.show(error.localizedDescription, recurringFailure: true)
        }
        func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) {
            failure = error.localizedDescription
            ErrorPresentation.shared.show(error.localizedDescription, recurringFailure: true)
        }
        func webView(_ webView: WKWebView, decidePolicyFor navigationAction: WKNavigationAction, decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
            if navigationAction.navigationType == .linkActivated {
                if let url = navigationAction.request.url, ["https", "http", "mailto"].contains(url.scheme?.lowercased() ?? "") { NSWorkspace.shared.open(url) }
                decisionHandler(.cancel)
            } else { decisionHandler(navigationAction.request.url?.scheme == "about" ? .allow : .cancel) }
        }
    }
}
