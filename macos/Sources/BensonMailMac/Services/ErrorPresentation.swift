import AppKit
import Foundation

/// Presents failures separately from the continuously changing listening status.
@MainActor final class ErrorPresentation {
    static let shared = ErrorPresentation()
    private var pending: [String] = []
    private var presenting = false
    private var recurring = Set<String>()
    private var current = ""

    static func fingerprint(_ message: String) -> String {
        message.replacingOccurrences(of: #"\b\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:?\d{2})?"#, with: "", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }
    func resetRecurring() { recurring.removeAll() }
    func show(_ message: String, recurringFailure: Bool = false) {
        guard !CommandLine.arguments.contains("--self-test"), !CommandLine.arguments.contains("--fixture") else { return }
        guard !message.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
        let key = Self.fingerprint(message)
        if recurringFailure && !recurring.insert(key).inserted { return }
        guard current != message, !pending.contains(message) else { return }
        pending.append(message)
        presentNext()
    }
    private func presentNext() {
        guard !presenting, !pending.isEmpty else { return }
        guard var window = NSApp.keyWindow ?? NSApp.mainWindow else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { self.presentNext() }
            return
        }
        while let sheet = window.attachedSheet { window = sheet }
        presenting = true; current = pending.removeFirst()
        let message = current
        let alert = NSAlert()
        alert.alertStyle = .critical
        alert.messageText = MA("操作遇到问题", "An error occurred", "Se produjo un error")
        alert.informativeText = MA("以下是完整错误详情，可复制后用于排查。", "Complete error details are shown below and can be copied for troubleshooting.", "Los detalles completos del error se muestran abajo y se pueden copiar para investigar.")
        alert.addButton(withTitle: T("知道了"))
        alert.addButton(withTitle: MA("复制错误详情", "Copy error details", "Copiar detalles del error"))
        let scroll = NSScrollView(frame: NSRect(x: 0, y: 0, width: 590, height: 260))
        scroll.hasVerticalScroller = true; scroll.borderType = .bezelBorder
        let text = NSTextView(frame: scroll.bounds)
        text.isEditable = false; text.isSelectable = true
        text.font = .monospacedSystemFont(ofSize: 12, weight: .regular)
        text.textContainerInset = NSSize(width: 8, height: 8)
        text.isVerticallyResizable = true; text.isHorizontallyResizable = false
        text.autoresizingMask = [.width]; text.textContainer?.widthTracksTextView = true
        text.string = message
        scroll.documentView = text; alert.accessoryView = scroll
        alert.beginSheetModal(for: window) { response in
            if response == .alertSecondButtonReturn {
                NSPasteboard.general.clearContents(); NSPasteboard.general.setString(message, forType: .string)
            }
            self.current = ""; self.presenting = false
            DispatchQueue.main.async { self.presentNext() }
        }
    }
}
