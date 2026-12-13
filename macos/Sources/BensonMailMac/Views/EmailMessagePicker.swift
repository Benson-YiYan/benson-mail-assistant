import AppKit
import UniformTypeIdentifiers

/// An imported EML is a message template, not an extra file attachment.
@MainActor func pickEmailMessage() -> URL? {
    let panel = NSOpenPanel()
    panel.canChooseFiles = true
    panel.canChooseDirectories = false
    panel.allowsMultipleSelection = false
    panel.allowedContentTypes = [UTType(filenameExtension: "eml") ?? .data]
    panel.title = MA("导入邮件", "Import email", "Importar correo")
    return panel.runModal() == .OK ? panel.url : nil
}
