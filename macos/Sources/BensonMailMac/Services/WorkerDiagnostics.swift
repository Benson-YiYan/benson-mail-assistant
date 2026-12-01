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
