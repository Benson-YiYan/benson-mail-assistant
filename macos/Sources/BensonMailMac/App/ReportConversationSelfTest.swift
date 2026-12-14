import AppKit
import Foundation

@MainActor
enum ReportConversationSelfTest {
    private struct Failure: LocalizedError {
        let message: String
        var errorDescription: String? { message }
    }
    private static func require(_ value: @autoclosure () -> Bool, _ reason: String) throws {
        if !value() { throw Failure(message: reason) }
    }
    /// A disk-backed synthetic worker boundary. It never opens mail, credentials or a network connection.
    @MainActor private final class WorkerFixture {
        let base: URL
        let history: URL
        var pauseNextSend = false
        var pending: CheckedContinuation<Void, Never>?
        var nextFailure = false
        var sendCount = 0
        var retryCount = 0
        var requestFiles: [URL] = []
        init(base: URL) { self.base = base; history = base.appendingPathComponent("fixture-history.json") }
        func release() { pending?.resume(); pending = nil }
        func run(_ arguments: [String]) async throws -> Data {
            let expectedArgumentCount = arguments.first == "--chat-history" ? 3 : 2
            guard arguments.count == expectedArgumentCount else { throw Failure(message: "private worker arguments malformed") }
            if nextFailure { nextFailure = false; return Data("{\"ok\":false,\"error\":\"synthetic offline failure\"}".utf8) }
            var saved = ((try? Data(contentsOf: history)).flatMap { try? JSONSerialization.jsonObject(with: $0) }) as? [String: [[String: Any]]] ?? [:]
            func snapshot(_ path: String, limit: Int) throws -> Data {
                let rows = saved[path] ?? []
                return try JSONSerialization.data(withJSONObject: ["messages": Array(rows.suffix(limit)),
                                                                    "message_count": rows.count,
                                                                    "compressed": rows.count >= 4])
            }
            switch arguments[0] {
            case "--chat-history":
                guard let limit = Int(arguments[2]), limit > 0 else { throw Failure(message: "invalid history window") }
                return try snapshot(arguments[1], limit: limit)
            case "--chat-send":
                let file = URL(fileURLWithPath: arguments[1])
                requestFiles.append(file)
                let mode = (try FileManager.default.attributesOfItem(atPath: file.path)[.posixPermissions] as? NSNumber)?.intValue
                try ReportConversationSelfTest.require(mode == 0o600, "private chat request permissions incorrect")
                let request = try JSONSerialization.jsonObject(with: Data(contentsOf: file)) as! [String: Any]
                let path = request["path"] as! String, text = request["text"] as! String, files = request["files"] as! [String]
                sendCount += 1
                if pauseNextSend {
                    pauseNextSend = false
                    try Data("# Streaming reply\n\n| Name | Value |".utf8).write(to: file.deletingPathExtension().appendingPathExtension("progress"), options: .atomic)
                    await withCheckedContinuation { pending = $0 }
                }
                // Read at operation time, just as the real worker does. The UI must not bake a language into the request.
                let settings = try JSONSerialization.jsonObject(with: Data(contentsOf: base.appendingPathComponent("settings.json"))) as! [String: String]
                let answer = settings["ui_language"] == "es" ? "Respuesta en español" : "Answer in English"
                var rows = saved[path] ?? []
                rows.append(["role": "user", "content": text, "files": files.map { ["name": URL(fileURLWithPath: $0).lastPathComponent, "size": 12] as [String: Any] }])
                rows.append(["role": "assistant", "content": answer])
                saved[path] = rows
                try JSONSerialization.data(withJSONObject: saved).write(to: history, options: .atomic)
                guard let limit = request["limit"] as? Int, limit > 0 else { throw Failure(message: "missing send result window") }
                return try snapshot(path, limit: limit)
            case "--report-retry":
                retryCount += 1
                let path = arguments[1]
                let settings = try JSONSerialization.jsonObject(with: Data(contentsOf: base.appendingPathComponent("settings.json"))) as! [String: String]
                let text = settings["ui_language"] == "es" ? "## 1. Correo nuevo\n\nResumen nuevo" : "## 1. New email\n\nNew summary"
                try Data(text.utf8).write(to: URL(fileURLWithPath: path), options: .atomic)
                return try JSONSerialization.data(withJSONObject: ["text": text, "path": path])
            default: throw Failure(message: "unexpected synthetic worker operation")
            }
        }
    }
    static func run(base: URL) async throws -> [String] {
        let stderrFixture = "ModuleNotFoundError: private_module secret@example.invalid sk-secret\nHTTP 503 errno=13\n"
        try require(ErrorPresentation.fingerprint("2026-12-14T12:34:56+08:00 [HTTP=401]") == "[HTTP=401]", "popup dedup must ignore timestamps and preserve diagnostic codes")
        let stderrFacts = WorkerStderrCapture.facts(stderrFixture).joined(separator: ";")
        try require(stderrFacts.contains("type=ModuleNotFoundError") && stderrFacts.contains("HTTP=503") && stderrFacts.contains("errno=13"), "worker stderr lost typed machine facts")
        try require(!stderrFacts.contains("private_module") && !stderrFacts.contains("secret"), "worker stderr exposed raw private text")

        let imeEditor = NSTextView()
        imeEditor.setMarkedText("wo'you'shen'me", selectedRange: NSRange(location: 14, length: 0),
                                replacementRange: NSRange(location: 0, length: 0))
        guard imeEditor.hasMarkedText() else { throw Failure(message: "synthetic IME composition did not start") }
        ChatComposer.synchronizeModelText("older saved draft", to: imeEditor)
        try require(imeEditor.hasMarkedText() && imeEditor.string == "wo'you'shen'me",
                    "background model refresh replaced unfinished IME composition")
        imeEditor.unmarkText()
        ChatComposer.synchronizeModelText("committed draft", to: imeEditor)
        try require(imeEditor.string == "committed draft", "committed draft did not synchronize after IME composition ended")
        let chatMarkdown = """
        # 标题一
        ## 标题二

        - 列表项一
        -- 列表项二

        > 引用内容

        | 项目 | 时间 |
        | --- | --- |
        | **午饭** | 12:00 |

        ```text
        literal **code**
        ```
        """
        let chatHTML = try MarkdownDocument.render(chatMarkdown)
        try require(chatHTML.contains("<h1>标题一</h1>") && chatHTML.contains("<h2>标题二</h2>"),
                    "chat Markdown headings did not render")
        try require(chatHTML.contains("<ul>") && chatHTML.contains("<blockquote>") &&
                    chatHTML.contains("<td><strong>午饭</strong></td>") &&
                    chatHTML.contains("literal **code**"),
                    "chat Markdown lists, quote, table, or code did not render")
        try require(chatHTML.contains("<ul>") && !chatHTML.contains("<script>"),
                    "chat Markdown renderer emitted unsafe HTML")
        let root = base.appendingPathComponent("report-conversation-fixture")
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        let settings = root.appendingPathComponent("settings.json")
        try Data("{\"ui_language\":\"es\"}".utf8).write(to: settings)
        let a = root.appendingPathComponent("report-a.md"), b = root.appendingPathComponent("report-b.md")
        let attachment = root.appendingPathComponent("additional-contract.txt")
        try Data("Original A".utf8).write(to: a); try Data("Original B".utf8).write(to: b)
        try Data("Synthetic additional contract".utf8).write(to: attachment)
        let worker = WorkerFixture(base: root)
        let chat = ReportConversationStore(base: root, executor: { try await worker.run($0) })
        await chat.load(a.path)
        try require(chat.state(a.path).loaded && chat.state(a.path).messages.isEmpty, "empty persistent chat did not restore")
        chat.draft("Question A", for: a.path); chat.addFiles([attachment, attachment], for: a.path)
        chat.draft("Unsent B", for: b.path)
        try require(chat.state(a.path).files == [attachment.path], "chosen files were duplicated")
        worker.pauseNextSend = true
        let sending = Task { await chat.send(a.path) }
        for _ in 0..<100 where worker.pending == nil { await Task.yield() }
        try require(worker.pending != nil && chat.state(a.path).busy, "in-flight send did not enter busy state")
        let progressDeadline = Date().addingTimeInterval(3)
        while chat.state(a.path).partialAnswer.isEmpty && Date() < progressDeadline {
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        try require(chat.state(a.path).streaming && chat.state(a.path).partialAnswer.contains("Streaming reply") && chat.state(a.path).messages.isEmpty,
                    "streamed answer did not arrive before worker completion")
        await chat.send(a.path)
        var wronglyRetried = false
        await chat.regenerate(a.path) { _, _, _ in wronglyRetried = true }
        await chat.load(b.path)
        try require(worker.sendCount == 1 && !wronglyRetried && worker.retryCount == 0, "duplicate send/regeneration bypassed busy guard")
        try require(chat.state(b.path).messages.isEmpty && chat.state(b.path).draft == "Unsent B", "opening another report leaked the first conversation")
        worker.release(); await sending.value
        try require(chat.state(a.path).messages.count == 2 && chat.state(a.path).messages.last?.content == "Respuesta en español", "Spanish answer not stored on the originating report")
        try require(chat.state(b.path).messages.isEmpty && chat.state(b.path).draft == "Unsent B", "completed first-report answer overwrote the second report")
        try require(chat.state(a.path).draft.isEmpty && chat.state(a.path).files.isEmpty && !chat.state(a.path).busy, "successful send did not clear its own composer")
        try require(worker.requestFiles.allSatisfy { !FileManager.default.fileExists(atPath: $0.path) }, "private request was left on disk")
        try require(worker.requestFiles.allSatisfy { !FileManager.default.fileExists(atPath: $0.deletingPathExtension().appendingPathExtension("progress").path) }, "private stream progress was left on disk")
        let restored = ReportConversationStore(base: root, executor: { try await worker.run($0) })
        await restored.load(a.path)
        try require(restored.state(a.path).messages.count == 2 && restored.state(a.path).messages.first?.files == [attachment.lastPathComponent], "persisted history/attachments were not restored in a fresh UI store")
        try Data("{\"ui_language\":\"en\"}".utf8).write(to: settings)
        restored.draft("Follow-up", for: a.path)
        await restored.send(a.path)
        try require(restored.state(a.path).messages.count == 4 && restored.state(a.path).compressed && restored.state(a.path).messages.last?.content == "Answer in English", "multi-turn/current-language/compression state incorrect")
        restored.draft("Keep this failed question", for: a.path); restored.addFiles([attachment], for: a.path)
        worker.nextFailure = true
        await restored.send(a.path)
        try require(restored.state(a.path).error.contains("synthetic offline failure") && !restored.state(a.path).busy && restored.state(a.path).draft == "Keep this failed question" && restored.state(a.path).files == [attachment.path] && restored.state(a.path).messages.count == 4, "failed send lost draft, files or prior history")
        var regenerated: (String, URL, String)?
        await restored.regenerate(a.path) { regenerated = ($0, $1, $2) }
        try require(regenerated?.0 == a.path && regenerated?.1 == a && regenerated?.2.contains("New summary") == true, "regenerated report applied to the wrong mail or language")
        let untouchedReport = try String(contentsOf: b, encoding: .utf8)
        try require(untouchedReport == "Original B", "regeneration modified another report")
        try require(restored.state(a.path).messages.count == 4, "report regeneration unexpectedly cleared conversation history")
        restored.draft("", for: b.path); restored.addFiles([attachment], for: b.path)
        await restored.send(b.path)
        try require(restored.state(b.path).messages.count == 2 && restored.state(b.path).messages.first?.content == "", "attachment-only question was rejected")
        let longReport = root.appendingPathComponent("report-long.md")
        var fixtureHistory = try JSONSerialization.jsonObject(with: Data(contentsOf: worker.history)) as! [String: [[String: Any]]]
        fixtureHistory[longReport.path] = (1...133).map { ["role": "user", "content": "Turn \($0)"] }
        try JSONSerialization.data(withJSONObject: fixtureHistory).write(to: worker.history, options: .atomic)
        await restored.load(longReport.path)
        try require(restored.state(longReport.path).messageCount == 133 &&
                    restored.state(longReport.path).messages.first?.content == "Turn 74", "initial history window should show the latest 60 messages")
        worker.nextFailure = true
        let failedPage = await restored.load(longReport.path, force: true, limit: 120, earlier: true)
        try require(!failedPage && restored.state(longReport.path).messages.first?.content == "Turn 74",
                    "failed earlier page replaced the current messages")
        let retrievedPage = await restored.load(longReport.path, force: true, limit: 120, earlier: true)
        try require(retrievedPage && restored.state(longReport.path).messages.first?.content == "Turn 14" &&
                    restored.state(longReport.path).messages.last?.content == "Turn 133",
                    "retry did not reveal the older messages in order")
        return ["offline native report/chat state: new/current-language summaries, persistent multi-turn history, extra file attachments, compression notice, busy guard, failed-draft preservation and no cross-mail result mixing"]
    }
}
