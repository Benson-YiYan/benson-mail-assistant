import Foundation

/// Only consume structured worker diagnostics. stdout/stderr from a failed
/// protocol exchange may contain mail content or even an OAuth credential.
enum WorkerDiagnostics {
    static func processExit(_ process: Process) -> String {
        process.terminationReason == .uncaughtSignal
            ? "[signal=\(process.terminationStatus)]" : "[exit=\(process.terminationStatus)]"
    }

    static func nativeError(_ error: Error) -> String {
        let native = error as NSError
        return "\(native.localizedDescription) [\(native.domain)=\(native.code)]"
    }

    static func message(_ value: [String: Any], fallback: String) -> String {
        let parts = [value["detail"], value["error"]].compactMap { $0 as? String }.filter { !$0.isEmpty }
        let text = parts.first.map { first in parts.dropFirst().reduce(first) { $0.contains($1) ? $0 : $0 + "\n" + $1 } } ?? fallback
        return ["error_code", "code"].reduce(text) { result, key in
            let raw = (value[key] as? String) ?? (value[key] as? NSNumber)?.stringValue
            guard let raw, !raw.isEmpty, !result.contains("[\(key)=\(raw)]") else { return result }
            // A typed code is an identifier, not a free-form response or URL.
            guard raw.utf8.allSatisfy({ (48...57).contains($0) || (65...90).contains($0) || (97...122).contains($0) || [45, 46, 95].contains($0) }) else { return result }
            return result + " [\(key)=\(raw)]"
        }
    }
}

/// Drain continuously, retaining only finite error categories and numeric codes.
/// Raw stderr can include mail text and credentials and must never reach the UI.
final class WorkerStderrCapture: @unchecked Sendable {
    let pipe = Pipe()
    private let lock = NSLock()
    private let completed = DispatchGroup()
    private var tokens = Set<String>()
    private var received = false
    init() {
        completed.enter()
        DispatchQueue.global(qos: .utility).async { [self] in
            var tail = ""
            while let data = try? pipe.fileHandleForReading.read(upToCount: 4096), !data.isEmpty {
                let text = tail + String(decoding: data, as: UTF8.self)
                let facts = Self.facts(text)
                lock.lock(); received = true
                for fact in facts where tokens.count < 24 { tokens.insert(fact) }
                lock.unlock()
                tail = String(text.suffix(128))
            }
            completed.leave()
        }
    }
    static func facts(_ text: String) -> [String] {
        var result: [String] = []
        let kinds = ["ModuleNotFoundError", "ImportError", "PermissionError", "FileNotFoundError", "TimeoutError", "MemoryError", "OSError", "RuntimeError", "ValueError", "TypeError", "JSONDecodeError"]
        for kind in kinds where text.contains(kind + ":") { result.append("type=" + kind) }
        if text.contains("[PYI-") || text.contains("Failed to load Python") { result.append("WORKER_BOOTLOADER_FAILED") }
        for pattern in [#"\bHTTP(?:=|\s+)([1-5]\d{2})\b"#, #"\b(?:errno|OS|Win32|winerror|EXIT|SMTP|TLS)=(-?\d{1,10})\b"#] {
            guard let regex = try? NSRegularExpression(pattern: pattern) else { continue }
            let source = text as NSString
            for match in regex.matches(in: text, range: NSRange(location: 0, length: source.length)).prefix(24) {
                result.append(source.substring(with: match.range).replacingOccurrences(of: " ", with: "="))
            }
        }
        return result
    }
    func finish() -> String {
        try? pipe.fileHandleForWriting.close()
        _ = completed.wait(timeout: .now() + 1)
        lock.lock(); defer { lock.unlock() }
        guard received else { return "" }
        return " [WORKER_STDERR" + (tokens.isEmpty ? "" : "; " + tokens.sorted().joined(separator: "; ")) + "]"
    }
}
