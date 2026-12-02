import Foundation

enum HTMLEmailText {
    static func looksLikeHTML(_ value: String) -> Bool {
        value.range(
            of: #"<([A-Za-z][A-Za-z0-9]*|!DOCTYPE|/[A-Za-z][A-Za-z0-9]*)\b[^>]*>"#,
            options: [.regularExpression, .caseInsensitive]
        ) != nil
    }

    static func readable(_ source: String) -> String {
        guard looksLikeHTML(source) else { return source }
        var value = replace(
            #"(?is)<(script|style)\b[^>]*>.*?</\1\s*>"#,
            in: source,
            with: " "
        )
        value = replace(#"(?s)<!--.*?-->"#, in: value, with: " ")
        value = replace(#"(?i)<br\s*/?>"#, in: value, with: "\n")
        value = replace(#"(?i)<li\b[^>]*>"#, in: value, with: "\n• ")
        value = replace(#"(?i)<(?:img)\b[^>]*\balt\s*=\s*["']([^"']*)["'][^>]*>"#,
                        in: value, with: "$1")
        value = replace(
            #"(?i)</?(?:address|article|aside|blockquote|div|footer|h[1-6]|header|main|nav|ol|p|pre|section|table|tr|ul)\b[^>]*>"#,
            in: value,
            with: "\n"
        )
        value = replace(#"(?i)</?(?:td|th)\b[^>]*>"#, in: value, with: "\t")
        value = replace(#"(?i)</?li\b[^>]*>"#, in: value, with: "\n")
        value = replace(#"(?i)<[^>]+>"#, in: value, with: " ")
        value = decodeEntities(value)
        value = value.replacingOccurrences(of: "\u{00A0}", with: " ")
        value = value.replacingOccurrences(of: "\r\n", with: "\n")
        value = value.replacingOccurrences(of: "\r", with: "\n")
        return normalizedLines(value)
    }

    static func readableBlockedReport(_ text: String) -> String {
        guard ["## 被屏蔽邮件原文", "## Blocked email original", "## Correo bloqueado: original"]
            .contains(where: { text.contains($0) }) else { return text }
        let pattern = #"(?ms)^(正文|Body|Cuerpo) \(text/html\):\r?\n(.*?)(?=\r?\n(?:\r?\n(?:正文|Body|Cuerpo) \(text/(?:plain|html)\):|\r?\n(?:附件|Attachments|Adjuntos):|`{3,}[ \t]*$)|\z)"#
        guard let expression = try? NSRegularExpression(pattern: pattern) else { return text }
        let result = NSMutableString(string: text)
        for match in expression.matches(in: text, range: NSRange(text.startIndex..., in: text)).reversed() {
            guard let title = Range(match.range(at: 1), in: text),
                  let html = Range(match.range(at: 2), in: text) else { continue }
            result.replaceCharacters(in: match.range, with: String(text[title]) + ":\n" + readable(String(text[html])))
        }
        return result as String
    }

    private static func replace(_ pattern: String, in value: String, with template: String) -> String {
        guard let expression = try? NSRegularExpression(pattern: pattern) else { return value }
        let range = NSRange(value.startIndex..<value.endIndex, in: value)
        return expression.stringByReplacingMatches(in: value, range: range, withTemplate: template)
    }

    private static func decodeEntities(_ value: String) -> String {
        var result = value
        let named = [
            "amp": "&", "apos": "'", "bull": "•", "copy": "©", "gt": ">",
            "hellip": "…", "laquo": "«", "ldquo": "“", "lsquo": "‘",
            "lt": "<", "mdash": "—", "middot": "·", "nbsp": " ",
            "ndash": "–", "quot": "\"", "raquo": "»", "rdquo": "”",
            "reg": "®", "rsquo": "’", "trade": "™",
        ]
        if let expression = try? NSRegularExpression(pattern: #"&([A-Za-z][A-Za-z0-9]+);"#) {
            let matches = expression.matches(in: result, range: NSRange(result.startIndex..<result.endIndex, in: result))
            for match in matches.reversed() {
                guard let whole = Range(match.range, in: result),
                      let nameRange = Range(match.range(at: 1), in: result),
                      let replacement = named[String(result[nameRange]).lowercased()] else { continue }
                result.replaceSubrange(whole, with: replacement)
            }
        }
        if let expression = try? NSRegularExpression(pattern: #"&#(x?)([0-9A-Fa-f]+);"#) {
            let matches = expression.matches(in: result, range: NSRange(result.startIndex..<result.endIndex, in: result))
            for match in matches.reversed() {
                guard let whole = Range(match.range, in: result),
                      let prefix = Range(match.range(at: 1), in: result),
                      let digits = Range(match.range(at: 2), in: result),
                      let code = UInt32(result[digits], radix: result[prefix].isEmpty ? 10 : 16),
                      let scalar = UnicodeScalar(code) else { continue }
                result.replaceSubrange(whole, with: String(scalar))
            }
        }
        return result
    }

    private static func normalizedLines(_ value: String) -> String {
        var lines: [String] = []
        var previousBlank = false
        for raw in value.components(separatedBy: "\n") {
            let line = replace(#"[ \t\f\v]+"#, in: raw, with: " ")
                .trimmingCharacters(in: .whitespaces)
            if line.isEmpty {
                if !lines.isEmpty && !previousBlank { lines.append("") }
                previousBlank = true
            } else {
                lines.append(line)
                previousBlank = false
            }
        }
        return lines.joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
