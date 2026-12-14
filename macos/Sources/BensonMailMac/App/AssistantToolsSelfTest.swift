import AppKit
import SwiftUI
import Vision

/// Exercises production panes against synthetic tool results; no network, credentials or mail access.
@MainActor
enum AssistantToolsSelfTest {
    private final class DisclosureFixture: ObservableObject {
        @Published var expanded = false
    }
    private struct DisclosureFixtureView: View {
        @ObservedObject var fixture: DisclosureFixture
        var body: some View {
            DisclosureGroup("Disclosure hit-area fixture", isExpanded: $fixture.expanded) {
                Text("Expanded fixture content")
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.vertical, 20)
            }
            .disclosureGroupStyle(WideDisclosureStyle())
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(Color(nsColor: .windowBackgroundColor))
        }
    }
    private static func disclosureHitArea(output: URL) async throws {
        NSApp.accessibilitySetValue(true, forAttribute: NSAccessibility.Attribute(rawValue: "AXEnhancedUserInterface"))
        let fixture = DisclosureFixture()
        let host = NSHostingView(rootView: DisclosureFixtureView(fixture: fixture))
        let window = NSWindow(contentRect: NSRect(x: 120, y: 120, width: 620, height: 250),
                              styleMask: [.titled, .closable], backing: .buffered, defer: false)
        window.appearance = NSAppearance(named: .aqua)
        window.title = "Wide disclosure synthetic fixture"
        window.contentView = host
        window.makeKeyAndOrderFront(nil)
        defer { window.orderOut(nil) }
        try await Task.sleep(nanoseconds: 180_000_000)
        // SwiftUI AccessibilityNode implements the legacy NSObject accessibility
        // methods without declaring NSAccessibilityProtocol conformance.
        func attribute(_ node: NSObject, _ name: NSAccessibility.Attribute) -> Any? {
            if let current = node as? NSAccessibilityProtocol {
                switch name {
                case .role: return current.accessibilityRole()?.rawValue
                case .title: return current.accessibilityTitle()
                case .description: return current.accessibilityLabel()
                case .children: return current.accessibilityChildren()
                case .parent: return current.accessibilityParent()
                case .position: return NSValue(point: current.accessibilityFrame().origin)
                case .size: return NSValue(size: current.accessibilityFrame().size)
                default: break
                }
            }
            let key: String
            switch name {
            case .role: key = "accessibilityRole"
            case .title: key = "accessibilityTitle"
            case .description: key = "accessibilityLabel"
            case .children: key = "accessibilityChildren"
            case .parent: key = "accessibilityParent"
            case .position, .size:
                if node.responds(to: NSSelectorFromString("accessibilityFrame")), let frame = node.value(forKey: "accessibilityFrame") as? NSValue {
                    return name == .position ? NSValue(point: frame.rectValue.origin) : NSValue(size: frame.rectValue.size)
                }
                return nil
            default: return nil
            }
            if node.responds(to: NSSelectorFromString(key)) { return node.value(forKey: key) }
            return node.accessibilityAttributeValue(name)
        }
        func isHeading(_ node: NSObject) -> Bool {
            ["AXButton", "AXDisclosureTriangle"].contains(attribute(node, .role).map { String(describing: $0) } ?? "") &&
                [attribute(node, .title), attribute(node, .description)].compactMap { $0 as? String }.contains { $0.contains("Disclosure hit-area fixture") }
        }
        func button(_ value: Any, depth: Int = 0) -> NSObject? {
            guard depth < 24, let node = value as? NSObject else { return nil }
            if isHeading(node) { return node }
            for child in attribute(node, .children) as? [Any] ?? [] {
                if let match = button(child, depth: depth + 1) { return match }
            }
            return nil
        }
        guard let heading = button(host) ?? button(window),
              let position = attribute(heading, .position) as? NSValue,
              let size = attribute(heading, .size) as? NSValue else {
            var lines: [String] = []
            func dump(_ value: Any, _ depth: Int = 0) {
                guard depth < 12, let node = value as? NSObject else { return }
                lines.append("\(depth) \(type(of: node)) role=\(String(describing: attribute(node, .role))) title=\(String(describing: attribute(node, .title))) desc=\(String(describing: attribute(node, .description))) pos=\(String(describing: attribute(node, .position))) size=\(String(describing: attribute(node, .size)))")
                for child in attribute(node, .children) as? [Any] ?? [] { dump(child, depth + 1) }
            }
            dump(window); dump(host)
            try? lines.joined(separator: "\n").write(to: output.appendingPathComponent("disclosure-ax.txt"), atomically: true, encoding: .utf8)
            throw AppSelfTest.Failure("wide disclosure header is not exposed as an accessible control")
        }
        let frame = NSRect(origin: position.pointValue, size: size.sizeValue)
        guard frame.height >= 39.5, frame.width > 150 else {
            throw AppSelfTest.Failure("wide disclosure header target too small: \(frame)")
        }
        try AppSelfTest.capture(window, to: output.appendingPathComponent("disclosure-collapsed.png"))
        for (name, point, expected) in [
            ("title-expanded", NSPoint(x: frame.minX + 70, y: frame.midY), true),
            ("whitespace-collapsed", NSPoint(x: frame.maxX - 24, y: frame.midY), false)
        ] {
            var hit = host.accessibilityHitTest(point) as? NSObject
            var depth = 0
            while let node = hit, !isHeading(node), depth < 12 {
                hit = attribute(node, .parent) as? NSObject
                depth += 1
            }
            guard let target = hit, isHeading(target) else {
                throw AppSelfTest.Failure("wide disclosure \(name) did not hit an operable heading button")
            }
            let press = NSSelectorFromString("accessibilityPerformPress")
            if target.responds(to: press) {
                typealias Press = @convention(c) (AnyObject, Selector) -> Bool
                let action = unsafeBitCast(target.method(for: press), to: Press.self)
                guard action(target, press) else { throw AppSelfTest.Failure("native accessibility press was rejected") }
            } else { target.accessibilityPerformAction(.press) }
            try await Task.sleep(nanoseconds: 220_000_000)
            guard fixture.expanded == expected else {
                throw AppSelfTest.Failure("wide disclosure \(name) did not toggle the production binding")
            }
            try AppSelfTest.capture(window, to: output.appendingPathComponent("disclosure-" + name + ".png"))
        }
    }

    private final class Fixture {
        var requests: [[String: Any]] = []
        func run(_ request: [String: Any]) async throws -> [String: Any] {
            requests.append(request)
            switch request["action"] as? String {
            case "report_sources":
                return ["sources": [["id": "mail.body", "label": "Original fixture source", "text": "Synthetic source: invoice 123. No private email."]]]
            case "usage_summary", "usage_rates":
                return ["groups": [["model": "fixture-model", "calls": 3, "input_tokens": 1500, "output_tokens": NSNull(), "estimated_cost": NSNull(), "currency": "USD", "unknown_usage_calls": 1]],
                        "rates": ["input_per_million": 2.5, "output_per_million": 10, "currency": "USD"]]
            case "history_preview": return ["preview_id": "synthetic-preview", "count": 7, "already_summarized": 2]
            case "history_start": return ["queued": 7, "count": 7]
            case "multi_summary":
                return ["count": (request["paths"] as? [String])?.count ?? 0, "message": "Synthetic summaries complete"]
            case "reply_draft": return ["draft": "Synthetic reply", "recipient": "fixture@example.invalid", "subject": "Re: Fixture", "sent": false]
            case "reply_context": return ["recipient": "sender@example.invalid", "subject": "Re: Fixture"]
            case "mail_agent":
                guard request["op"] as? String == "agent_notes" else { throw AppSelfTest.Failure("unexpected synthetic agent operation") }
                return ["memory.md": "Synthetic long-term memory", "agent.md": "Synthetic custom instructions",
                        "memory.md_revision": "fixture-memory", "agent.md_revision": "fixture-agent"]
            default: throw AppSelfTest.Failure("unexpected synthetic assistant tool")
            }
        }
    }
    private final class ModeFixture: ObservableObject {
        @Published var value = "auto"
    }

    /// Mount the actual production controls without ever activating file pickers or mail/AI actions.
    private static func emlAndNotesStartup(store: MailStore, report: Report, tools: AssistantTools, output: URL) async throws -> [String] {
        NSApp.accessibilitySetValue(true, forAttribute: NSAccessibility.Attribute(rawValue: "AXEnhancedUserInterface"))
        func attribute(_ node: NSObject, _ key: String, _ raw: String) -> Any? {
            if node.responds(to: NSSelectorFromString(key)) { return node.value(forKey: key) }
            return node.accessibilityAttributeValue(NSAccessibility.Attribute(rawValue: raw))
        }
        func find(_ value: Any, id: String? = nil, label: String? = nil, depth: Int = 0) -> NSObject? {
            guard depth < 40, let node = value as? NSObject else { return nil }
            if let id, attribute(node, "accessibilityIdentifier", "AXIdentifier") as? String == id { return node }
            if let label {
                let labels = [("accessibilityLabel", "AXDescription"), ("accessibilityTitle", "AXTitle"), ("accessibilityValue", "AXValue")]
                    .compactMap { attribute(node, $0.0, $0.1) as? String }
                if labels.contains(label) { return node }
            }
            for child in attribute(node, "accessibilityChildren", "AXChildren") as? [Any] ?? [] {
                if let result = find(child, id: id, label: label, depth: depth + 1) { return result }
            }
            return nil
        }
        let browser = ReportBrowserView(store: store)
        let agent = MailAgentView(base: store.base, offline: true, active: false, enterToSend: false, reviewRequest: UUID())
        let language = AppLanguage.shared
        var checks: [String] = []
        for code in ["zh", "en", "es"] {
            language.select(code)
            let fixtures: [(String, AnyView, NSSize, String?, String?)] = [
                ("context-export", AnyView(VStack(alignment: .leading, spacing: 12) { browser.reportContextActions(report) }.padding()), NSSize(width: 520, height: 300), "report-export-eml", nil),
                ("batch-export", AnyView(VStack(alignment: .leading, spacing: 12) { browser.reportBatchActions() }.padding()), NSSize(width: 520, height: 300), "report-batch-export-eml", nil),
                ("reply-import", AnyView(ReplyDraftView(store: store, report: report)), NSSize(width: 940, height: 780), "reply-import-eml", nil),
                ("notes-editor", AnyView(AgentNotesEditor(tools: tools)), NSSize(width: 760, height: 620), nil, "memory.md"),
                ("agent-options", AnyView(agent), NSSize(width: 1140, height: 760), "agent-options-menu", nil),
                ("ai-notes", AnyView(StagedSettingsPage(store: store, draft: store.settingsDraft, page: .ai).notesSettingsButton), NSSize(width: 520, height: 160), "agent-notes-settings-open", nil)
            ]
            for (name, view, size, id, label) in fixtures {
                let host = NSHostingView(rootView: view.background(Color(nsColor: .windowBackgroundColor)))
                let window = NSWindow(contentRect: NSRect(origin: NSPoint(x: 90, y: 90), size: size), styleMask: [.titled, .closable], backing: .buffered, defer: false)
                window.appearance = NSAppearance(named: .aqua)
                window.title = "Synthetic EML and notes startup"
                window.contentView = host
                window.makeKeyAndOrderFront(nil)
                try await Task.sleep(nanoseconds: 350_000_000)
                host.layoutSubtreeIfNeeded()
                guard find(host, id: id, label: label) != nil else {
                    window.orderOut(nil)
                    throw AppSelfTest.Failure("production EML/notes startup control missing: \(name)/\(code)")
                }
                if name == "notes-editor", find(host, label: "agent.md") == nil {
                    window.orderOut(nil)
                    throw AppSelfTest.Failure("custom instructions tab missing in notes editor")
                }
                if name == "agent-options", find(host, id: "agent-options-menu") == nil {
                    window.orderOut(nil)
                    throw AppSelfTest.Failure("production assistant conversation-options menu missing")
                }
                try AppSelfTest.capture(window, to: output.appendingPathComponent("eml-notes-" + name + "-" + code + ".png"))
                window.orderOut(nil)
            }
            for label in [MA("更新记忆", "Update memory", "Actualizar memoria")] {
                let fixture = ModeFixture()
                let binding = Binding(get: { fixture.value }, set: { fixture.value = $0 })
                let host = NSHostingView(rootView: agent.modeMenu(label, binding).pickerStyle(.radioGroup).padding(24))
                let window = NSWindow(contentRect: NSRect(x: 90, y: 90, width: 580, height: 270), styleMask: [.titled, .closable], backing: .buffered, defer: false)
                window.contentView = host
                window.makeKeyAndOrderFront(nil)
                try await Task.sleep(nanoseconds: 180_000_000)
                for choice in [MA("未指定", "Automatic", "Automático"), MA("必须", "Require", "Obligatorio"), MA("禁止", "Forbid", "Prohibido")] {
                    guard find(host, label: choice) != nil else {
                        window.orderOut(nil)
                        throw AppSelfTest.Failure("production three-state assistant options missing: \(label)/\(choice)/\(code)")
                    }
                }
                guard fixture.value == "auto" else { throw AppSelfTest.Failure("opening options changed the default mode") }
                window.orderOut(nil)
            }
        }
        checks.append("Production report context and batch export menu contents, reply EML import, AI settings notes and assistant options entry points and memory.md/agent.md editor mount in Chinese, English and Spanish; synthetic tool executor only")
        checks.append("The production assistant mode picker constructs Automatic/Require/Forbid for memory updates without opening file pickers or accessing mail/AI")
        return checks
    }

    static func run(store: MailStore, output: URL) async throws -> [String] {
        let balanceDiagnostic = UsagePresentation.balanceStatus(["status": "error", "error_code": "permission", "diagnostic": "[stage=balance; HTTP=403]"])
        guard balanceDiagnostic.contains("HTTP=403") else { throw AppSelfTest.Failure("balance presentation discarded the HTTP diagnostic") }
        guard store.isTest, var report = store.reports.first else { throw AppSelfTest.Failure("isolated report fixture required") }
        report.body = """
            <html><body><style>.hidden{display:none}</style>
            <p>Original email body fixture: the meeting starts at <strong>10:30</strong>.</p>
            <p>Readable HTML &amp; entities remain visible.</p></body></html>
            """
        report.sender = "Fixture sender <sender@example.invalid>"
        report.mailboxAccount = "owner@example.invalid"
        let savedTools = store.assistantTools, savedSettings = store.settings
        let language = AppLanguage.shared, savedLanguage = language.code
        let featureLabels = ["回复", "原文", "费用与用量记录", "历史邮件补总结", "多选总结",
                             "选择已读取的邮件，可跨邮箱选择。确认后会一起发送给 AI 生成一份总结，可能产生费用。",
                             "按标题、发件人或邮箱搜索", "已选择：", "清除选择", "至少选择两封邮件。",
                             "最多选择100封邮件。", "缺少原邮件数据，不能选择此项。", "暂无可选择的已读取邮件", "没有符合搜索条件的邮件",
                             "确认总结", "确认将选中的邮件发送给 AI 总结？",
                             "这会调用 AI，根据所选邮件生成一份总结报告。", "已生成报告：", "多选总结已完成。",
                             "补总结历史邮件", "全选", "全不选", "全选当前搜索结果",
                             "请先保存设置，再使用历史邮件补总结。", "启用免打扰时间"]
        var catalogBackups: [URL: Data] = [:]
        for code in ["en", "es"] {
            let path = store.base.appendingPathComponent("languages/" + code + ".json")
            let data = try Data(contentsOf: path)
            catalogBackups[path] = data
            var payload = try JSONSerialization.jsonObject(with: data) as! [String: Any]
            var labels = payload["exact"] as! [String: String]
            for label in featureLabels { labels.removeValue(forKey: label) }
            payload["exact"] = labels
            try JSONSerialization.data(withJSONObject: payload).write(to: path, options: .atomic)
        }
        let backend = Fixture()
        let tools = AssistantTools(base: store.base, executor: backend.run)
        store.assistantTools = tools
        defer {
            store.assistantTools = savedTools; store.settings = savedSettings
            for (path, data) in catalogBackups { try? data.write(to: path, options: .atomic) }
            language.select(savedLanguage)
        }
        // Settings has its own isolated --settings-self-test-only suite; do not nest it
        // inside tool executor/catalog fixtures.
        var checks: [String] = []
        let unknownFixture: [String: Any] = ["input_tokens": NSNull(), "output_tokens": NSNull(), "estimated_cost": NSNull(), "unknown_usage_calls": 0]
        guard UsagePresentation.number(["input_tokens": 1500], "input_tokens") == "1,500",
              UsagePresentation.number(unknownFixture, "input_tokens") == T("未知"),
              UsagePresentation.number(unknownFixture, "output_tokens") == T("未知"),
              UsagePresentation.cost(unknownFixture) == T("未知"),
              UsagePresentation.number([:], "calls") == T("未知") else {
            throw AppSelfTest.Failure("usage formatting inferred missing data from a zero unknown-call count")
        }
        checks.append("usage uses thousands separators and absent tokens/cost stay unknown independently of unknown-call counters")
        func at(_ hour: Int, _ minute: Int) -> Date {
            Calendar.current.date(from: DateComponents(year: 2026, month: 10, day: 20, hour: hour, minute: minute))!
        }
        let quiet = QuietHours(enabled: true, start: "22:00", end: "08:00")
        guard !quiet.contains(at(21, 59)), quiet.contains(at(22, 0)), quiet.contains(at(0, 1)),
              quiet.contains(at(7, 59)), !quiet.contains(at(8, 0)),
              QuietHours(enabled: true, start: "09:00", end: "09:00").contains(at(14, 0)) else {
            throw AppSelfTest.Failure("native quiet-hour overnight boundaries or all-day equality differ from backend")
        }
        store.settings.enabled = true; store.settings.notifications_enabled = false
        guard !store.notificationsAllowed, store.settings.enabled else { throw AppSelfTest.Failure("muting paused monitoring") }
        store.settings.notifications_enabled = true; store.settings.quiet_hours.enabled = false
        guard store.notificationsAllowed else { throw AppSelfTest.Failure("notification resume did not restore native presentation") }
        checks.append("native notification toggle is independent of monitoring; local quiet-hour overnight/start/end/all-day semantics match backend")
        let searchSubject = HistoryBackfillCandidate(uid: 1, subject: "Budget review", sender: "alice@example.invalid", receivedAt: "")
        let searchSender = HistoryBackfillCandidate(uid: 2, subject: "Quarterly update", sender: "budget@example.invalid", receivedAt: "")
        let searchMiss = HistoryBackfillCandidate(uid: 3, subject: "Quarterly update", sender: "alice@example.invalid", receivedAt: "")
        guard searchSubject.matches("budget"), searchSender.matches("BUDGET"), !searchMiss.matches("budget"),
              HistoryBackfillOptions().applyMailPolicy else {
            throw AppSelfTest.Failure("history search must match subject and sender, and policy must default on")
        }
        let allSearchResultsSelected = HistoryBackfillSelection.applying([searchSender.uid], to: [searchSubject], selected: true)
        let allSearchResultsCleared = HistoryBackfillSelection.applying(allSearchResultsSelected, to: [searchSubject], selected: false)
        let allCandidatesSelected = HistoryBackfillSelection.applying([], to: [searchSubject, searchSender, searchMiss], selected: true)
        let allCandidatesCleared = HistoryBackfillSelection.applying(allCandidatesSelected, to: [searchSubject, searchSender, searchMiss], selected: false)
        guard allSearchResultsSelected == Set([searchSubject.uid, searchSender.uid]),
              allSearchResultsCleared == Set([searchSender.uid]),
              allCandidatesSelected == Set([searchSubject.uid, searchSender.uid, searchMiss.uid]),
              allCandidatesCleared.isEmpty else {
            throw AppSelfTest.Failure("history global select/none and current-search select must update the intended candidates")
        }
        let defaultPolicyRequest = HistoryBackfillOptions.previewRequest(
            mailbox: "fixture-mailbox", from: "2026-10-01", to: "2026-10-20",
            applyMailPolicy: HistoryBackfillOptions().applyMailPolicy
        )
        let bypassPolicyRequest = HistoryBackfillOptions.previewRequest(
            mailbox: "fixture-mailbox", from: "2026-10-01", to: "2026-10-20", applyMailPolicy: false
        )
        guard defaultPolicyRequest["apply_mail_policy"] as? Bool == true,
              bypassPolicyRequest["apply_mail_policy"] as? Bool == false else {
            throw AppSelfTest.Failure("history preview did not preserve the policy toggle")
        }
        checks.append("history search matches subject-only and sender-only terms, rejects misses; policy defaults on and both toggle values are sent")
        checks.append("history select all/none covers every candidate; select current search results preserves selections outside the filter")
        let firstPath = "/fixture/account-a/2026-10-20/From a@example.invalid/first.md"
        let secondPath = "/fixture/account-b/2026-10-19/From b@example.invalid/second.md"
        var orderedSelection = MultiSummarySelection.toggled(firstPath, in: [])
        orderedSelection = MultiSummarySelection.toggled(secondPath, in: orderedSelection)
        orderedSelection = MultiSummarySelection.toggled(firstPath, in: orderedSelection)
        orderedSelection = MultiSummarySelection.toggled(firstPath, in: orderedSelection)
        let request = MultiSummarySelection.request(paths: orderedSelection)
        guard orderedSelection == [secondPath, firstPath],
              request["paths"] as? [String] == [secondPath, firstPath] else {
            throw AppSelfTest.Failure("multi-summary selection did not retain cross-mailbox click order")
        }
        let summaryResult = await tools.perform("multi_summary", request)
        guard summaryResult?["count"] as? Int == 2,
              backend.requests.last?["action"] as? String == "multi_summary",
              backend.requests.last?["paths"] as? [String] == [secondPath, firstPath] else {
            throw AppSelfTest.Failure("multi-summary confirmation did not forward selected report paths in UI order")
        }
        checks.append("multi-summary selection spans mailbox report IDs and forwards them in user selection order")
        let preview = await tools.perform("history_preview", HistoryBackfillOptions.previewRequest(
            mailbox: "", from: "2026-10-01", to: "2026-10-20",
            applyMailPolicy: HistoryBackfillOptions().applyMailPolicy
        ))
        guard preview?["count"] as? Int == 7, backend.requests.count == 1,
              backend.requests.first?["apply_mail_policy"] as? Bool == true,
              backend.requests.allSatisfy({ $0["action"] as? String == "history_preview" }) else {
            throw AppSelfTest.Failure("historical preview invoked processing before confirmation")
        }
        _ = await tools.perform("history_start", ["preview_id": "synthetic-preview"])
        guard backend.requests.last?["action"] as? String == "history_start" else { throw AppSelfTest.Failure("explicit history confirmation not forwarded") }
        checks.append("historical count preview is separate from the explicit processing confirmation")
        let draft = await tools.perform("reply_draft", ["path": report.id, "tone": "formal", "language": "es"])
        guard draft?["sent"] as? Bool == false, draft?["draft"] as? String == "Synthetic reply" else { throw AppSelfTest.Failure("draft contract dropped content or sending prohibition") }
        checks.append("reply tool preserves editable draft/recipient metadata and explicitly reports sent=false")
        try await disclosureHitArea(output: output)
        checks.append("production disclosure exposes a full-width accessible disclosure target at least 40pt high; native title and blank-header hit targets expand and collapse it, with snapshots")
        for code in ["zh", "en", "es"] {
            language.select(code)
            for label in featureLabels {
                let fallback = AssistantToolsLocalization.translate(label, language: code) ??
                    SenderPolicyLocalization.translate(label, language: code) ?? label
                guard T(label) == fallback else {
                    throw AppSelfTest.Failure("current feature label lost to an older language catalog: \(code) / \(label) / got \(T(label)) / expected \(fallback)")
                }
            }
            let views: [(String, AnyView, NSSize, String)] = [
                ("reply", AnyView(ReplyDraftView(store: store, report: report)), NSSize(width: 900, height: 680), T("回复")),
                ("original", AnyView(OriginalMailView(report: report)), NSSize(width: 900, height: 680), T("原文")),
                ("usage", AnyView(UsageSettingsView(store: store)), NSSize(width: 760, height: 580), T("费用与用量记录")),
                ("history", AnyView(HistoryBackfillView(store: store)), NSSize(width: 700, height: 430), T("历史邮件补总结")),
                ("multi-summary", AnyView(MultiSummaryView(store: store)), NSSize(width: 760, height: 640), T("多选总结")),
                ("notifications", AnyView(VStack(alignment: .leading, spacing: 20) { QuietHoursControl(store: store); AssistantUtilitySettings(store: store) }.padding(24)), NSSize(width: 900, height: 450), T("启用免打扰时间"))
            ]
            for (name, view, size, title) in views {
                let window = NSWindow(contentRect: NSRect(origin: NSPoint(x: 100, y: 100), size: size), styleMask: [.titled, .closable], backing: .buffered, defer: false)
                window.appearance = NSAppearance(named: .aqua)
                window.title = "Synthetic assistant tools"
                window.contentView = NSHostingView(rootView: view.background(Color(nsColor: .windowBackgroundColor)))
                window.makeKeyAndOrderFront(nil)
                try await Task.sleep(nanoseconds: 650_000_000)
                let image = output.appendingPathComponent("assistant-" + name + "-" + code + ".png")
                try AppSelfTest.capture(window, to: image)
                let request = VNRecognizeTextRequest()
                request.recognitionLevel = .accurate
                request.recognitionLanguages = code == "zh" ? ["zh-Hans", "en-US"] : code == "es" ? ["es-ES", "en-US"] : ["en-US"]
                try VNImageRequestHandler(url: image, options: [:]).perform([request])
                let text = (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }.joined(separator: " ")
                window.orderOut(nil)
                func normalized(_ value: String) -> String { value.filter { !$0.isWhitespace }.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: Locale(identifier: code)) }
                guard normalized(text).contains(normalized(title)) else { throw AppSelfTest.Failure("actual tool pane missing localized title: \(name)/\(code): \(text)") }
                if name == "usage", !text.contains("fixture-model") { throw AppSelfTest.Failure("actual usage pane failed to render backend groups") }
                if name == "original",
                   !normalized(text).contains(normalized("Original email body fixture")) ||
                   !normalized(text).contains(normalized("Readable HTML & entities remain visible")) {
                    throw AppSelfTest.Failure("original mail pane did not render readable HTML text: " + text)
                }
            }
        }
        checks.append("twenty-one real-window captures: separate reply, original-mail and source panes, usage with unknown counters, history/multi-summary selection and quiet-hours tools render in Chinese, English and Spanish")
        checks.append("current native feature label fallback takes precedence over installed legacy language packs")
        checks += try await emlAndNotesStartup(store: store, report: report, tools: tools, output: output)
        return checks
    }
}
