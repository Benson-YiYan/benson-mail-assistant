import AppKit
import Foundation
import Security

/// Installs only this user's launch agents. State and credentials survive upgrades.
enum ServiceInstaller {
    static let label = "com.benson.codex-mail-163"
    static func reportMigrationCompleted(home: URL) -> Bool {
        let journal = home.appendingPathComponent("report-layout-migration.json")
        guard let bytes = try? Data(contentsOf: journal),
              let value = try? JSONSerialization.jsonObject(with: bytes) as? [String: Any],
              value["schema_version"] as? Int == 1,
              let moves = value["moves"] as? [[String: Any]] else { return false }
        return moves.allSatisfy { $0["status"] as? String == "done" }
    }
    static var worker: URL {
        Bundle.main.bundleURL.appendingPathComponent("Contents/Resources/worker/MailWorker")
    }
    static func prepare(base: URL, home: URL = FileManager.default.homeDirectoryForCurrentUser,
                        app: URL = Bundle.main.bundleURL, executable: URL = worker) throws -> URL {
        let fm = FileManager.default
        guard fm.isExecutableFile(atPath: executable.path) else {
            throw MailCredentials.Failure("安装包缺少后台组件，请重新安装完整的邮件小秘书。")
        }
        // A mounted installer/translocated copy is not a persistent service location.
        if app.path.hasPrefix("/Volumes/") || app.path.contains("/AppTranslocation/") {
            throw MailCredentials.Failure("请先将邮件小秘书拖入“应用程序”文件夹，再从那里打开。")
        }
        try fm.createDirectory(at: base, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let directory = home.appendingPathComponent("Library/LaunchAgents")
        try fm.createDirectory(at: directory, withIntermediateDirectories: true)
        let agent = directory.appendingPathComponent(label + ".plist")
        let value: [String: Any] = [
            "Label": label,
            "ProgramArguments": [executable.path, "--home", base.path, "--app", app.path, "--daemon"],
            "WorkingDirectory": base.path,
            "RunAtLoad": true, "KeepAlive": true, "ThrottleInterval": 15,
            "StandardOutPath": base.appendingPathComponent("daemon.log").path,
            "StandardErrorPath": base.appendingPathComponent("daemon-error.log").path,
            "EnvironmentVariables": ["PATH": "/usr/bin:/bin:/usr/sbin:/sbin:/opt/homebrew/bin:/usr/local/bin"],
        ]
        let bytes = try PropertyListSerialization.data(fromPropertyList: value, format: .xml, options: 0)
        if (try? Data(contentsOf: agent)) != bytes {
            // The caller stops/reloads an old job only after pending processing finishes.
            try bytes.write(to: agent, options: .atomic)
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: agent.path)
        }
        return agent
    }
    static func launch(base: URL) throws {
        let domain = "gui/\(getuid())"
        let target = domain + "/" + label
        let agent = try prepare(base: base)
        let marker = base.appendingPathComponent("worker-installation.json")
        let fingerprint = worker.path + "|" + (Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "dev")
        let previous = (try? String(contentsOf: marker, encoding: .utf8)) ?? ""
        _ = MailStore.run("/bin/launchctl", ["enable", target])
        if previous != fingerprint {
            let status = base.appendingPathComponent("mail_watch/service.json")
            let deadline = Date().addingTimeInterval(920)
            while Date() < deadline,
                  MailStore.run("/bin/launchctl", ["print", target]) == 0,
                  let bytes = try? Data(contentsOf: status),
                  let value = try? JSONSerialization.jsonObject(with: bytes) as? [String: Any],
                  let phase = value["phase"] as? String, ["checking", "analyzing"].contains(phase),
                  let raw = value["heartbeat"] as? String,
                  let heartbeat = MailStore.parseDate(raw),
                  Date().timeIntervalSince(heartbeat) < 1100 {
                Thread.sleep(forTimeInterval: 1)
            }
            _ = MailStore.run("/bin/launchctl", ["bootout", target])
        } else if MailStore.run("/bin/launchctl", ["kickstart", target]) == 0 { return }
        guard MailStore.run("/bin/launchctl", ["bootstrap", domain, agent.path]) == 0 else {
            throw MailCredentials.Failure("无法注册后台服务。请在系统设置 → 通用 → 登录项中检查是否允许后台运行。")
        }
        try fingerprint.write(to: marker, atomically: true, encoding: .utf8)
    }
    static func stop(name: String = label) throws {
        let target = "gui/\(getuid())/" + name
        _ = MailStore.run("/bin/launchctl", ["bootout", target])
        guard MailStore.run("/bin/launchctl", ["print", target]) != 0 else {
            throw MailCredentials.Failure("后台服务仍未退出，请稍后重试。")
        }
    }
    struct UninstallOptions {
        var preserveConfiguration = false
        var preserveReports = true
        var preserveMailAgent = true
        var deleteReports: Bool { !preserveReports }
    }
    @MainActor static func uninstallChoices() -> (NSStackView, NSButton, NSButton, NSButton) {
        let preserve = NSButton(checkboxWithTitle: T("保留配置"), target: nil, action: nil)
        preserve.state = .off
        preserve.setAccessibilityIdentifier("uninstall-preserve-config")
        let reports = NSButton(checkboxWithTitle: T("保留邮件报告"), target: nil, action: nil)
        reports.state = .on
        reports.setAccessibilityIdentifier("uninstall-preserve-reports")
        let agent = NSButton(checkboxWithTitle: MA("保留小秘书对话和工作区", "Keep MailAgent chats and workspace", "Conservar las conversaciones y el espacio de trabajo"), target: nil, action: nil)
        agent.state = .on
        agent.setAccessibilityIdentifier("uninstall-preserve-mail-agent")
        let explanation = NSTextField(wrappingLabelWithString: T("勾选表示保留，取消勾选表示删除。邮件报告默认保留。"))
        explanation.preferredMaxLayoutWidth = 340
        let stack = NSStackView(views: [preserve, reports, agent, explanation])
        stack.orientation = .vertical; stack.alignment = .leading; stack.spacing = 10
        stack.setFrameSize(NSSize(width: 340, height: stack.fittingSize.height))
        return (stack, preserve, reports, agent)
    }
    @MainActor static func runReportConfirmation(_ alert: NSAlert) -> NSApplication.ModalResponse {
        // Both Escape and Return must cancel this destructive confirmation, including when another app had focus.
        let monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            if [UInt16(53), UInt16(36), UInt16(76)].contains(event.keyCode), NSApp.modalWindow === alert.window {
                NSApp.stopModal(withCode: .alertSecondButtonReturn)
                return nil
            }
            return event
        }
        defer { if let monitor { NSEvent.removeMonitor(monitor) } }
        NSApp.activate(ignoringOtherApps: true)
        return alert.runModal()
    }
    /// Authorization always precedes service, credential, report or application removal.
    @MainActor @discardableResult static func performWhenAuthorized(
        options: UninstallOptions, reports: URL,
        confirmation: @MainActor (NSAlert) -> NSApplication.ModalResponse = { runReportConfirmation($0) },
        operation: () throws -> Void
    ) rethrows -> Bool {
        if options.deleteReports {
            let warning = NSAlert()
            warning.alertStyle = .warning
            warning.messageText = T("确认删除邮件报告？")
            warning.informativeText = T("将永久删除以下目录日期子文件夹中由邮件小秘书生成的 Markdown / TXT 报告及对应邮件索引，并清理空的日期子文件夹。其他文件和所选根目录保留。此操作无法撤销。") + "\n\n" + reports.path
            warning.addButton(withTitle: T("删除报告并卸载"))
            warning.addButton(withTitle: T("取消"))
            warning.layout()
            warning.buttons[0].keyEquivalent = ""
            warning.buttons[1].keyEquivalent = "\r"
            guard confirmation(warning) == .alertFirstButtonReturn else { return false }
        }
        try operation()
        return true
    }
    @MainActor static func uninstall(base: URL) {
        let alert = NSAlert()
        alert.messageText = T("卸载邮件小秘书？")
        alert.informativeText = T("将停止后台服务并移除应用、缓存和登录项。请选择要保留的内容。")
        let (choices, preserve, preserveReports, preserveAgent) = uninstallChoices()
        alert.accessoryView = choices
        alert.addButton(withTitle: T("卸载")); alert.addButton(withTitle: T("取消"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let options = UninstallOptions(preserveConfiguration: preserve.state == .on, preserveReports: preserveReports.state == .on, preserveMailAgent: preserveAgent.state == .on)
        do {
            try performWhenAuthorized(options: options, reports: MailStore.shared.output.standardizedFileURL) {
                let fm = FileManager.default
                let ownedWorkspace = try workspaceItemsForUninstall(base: base, bundle: Bundle.main.bundleURL)
                let domain = "gui/\(getuid())"
                for name in [label, "com.benson.mail-ui"] {
                    _ = MailStore.run("/bin/launchctl", ["bootout", domain + "/" + name])
                    let path = fm.homeDirectoryForCurrentUser.appendingPathComponent("Library/LaunchAgents/\(name).plist")
                    if fm.fileExists(atPath: path.path) { try fm.removeItem(at: path) }
                }
                if !options.preserveConfiguration {
                    for service in ["Codex-Mail-163", "BensonMail-IMAP", MailCredentials.mailboxService, "BensonMail-AI-API"] {
                        SecItemDelete([kSecClass as String: kSecClassGenericPassword,
                                       kSecAttrService as String: service] as CFDictionary)
                    }
                }
                // Reports may have been deliberately saved inside the app's data directory.
                let reports = MailStore.shared.output.standardizedFileURL
                var retainedSettings = MailStore.shared.settings
                var retainedMetadata: [String: Data] = [:]
                if options.deleteReports {
                    try removeReports(in: reports)
                } else {
                    let needsRelocation = reports.path == base.standardizedFileURL.path ||
                        reports.path.hasPrefix(base.standardizedFileURL.path + "/") ||
                        reports.path.hasPrefix(Bundle.main.bundleURL.path + "/")
                    let preserved = needsRelocation
                        ? fm.homeDirectoryForCurrentUser.appendingPathComponent("Documents/邮件-卸载保留-" + UUID().uuidString.prefix(8))
                        : nil
                    retainedMetadata = try metadataForPreservedReports(in: reports, base: base, relocatedTo: preserved)
                    if let preserved, fm.fileExists(atPath: reports.path) {
                        try fm.createDirectory(at: preserved, withIntermediateDirectories: true)
                        // Only readable reports leave the app-data root. Their original
                        // message data stays private, re-keyed to the new report paths.
                        try preserveReportFiles(in: reports, to: preserved)
                        retainedSettings.output_dir = preserved.path
                    }
                }
                if !options.preserveMailAgent {
                    for item in ownedWorkspace { try fm.trashItem(at: item, resultingItemURL: nil) }
                }
                try removeUserData(base: base, preserving: options.preserveConfiguration ? retainedSettings : nil,
                                   preservingReportMetadata: retainedMetadata, preservingMailAgent: options.preserveMailAgent)
                try fm.trashItem(at: Bundle.main.bundleURL, resultingItemURL: nil)
                MailStore.shared.uninstalling = true
                NSApp.terminate(nil)
            }
        } catch {
            let failure = NSAlert(); failure.messageText = T("卸载未完成")
            failure.informativeText = T(error.localizedDescription); failure.runModal()
        }
    }
    private struct ReportFile {
        let url: URL
        let relative: [String]
    }
    /// Recognize only legacy day/report and account/day/From sender/report families.
    /// Enumerate without following links; do not treat arbitrary Markdown as app data.
    private static func reportFiles(in root: URL) throws -> [ReportFile] {
        let fm = FileManager.default
        let keys: Set<URLResourceKey> = [.isDirectoryKey, .isRegularFileKey, .isSymbolicLinkKey]
        guard let rootValues = try? root.resourceValues(forKeys: keys), rootValues.isDirectory == true,
              rootValues.isSymbolicLink != true else { return [] }
        guard let entries = fm.enumerator(at: root, includingPropertiesForKeys: Array(keys), options: [.skipsHiddenFiles, .skipsPackageDescendants]) else { return [] }
        var result: [ReportFile] = []
        while let file = entries.nextObject() as? URL {
            let info = try file.resourceValues(forKeys: keys)
            // URL enumerators never descend symlinks. Calling skipDescendants on
            // a symlink can skip the next real sibling directory on macOS.
            if info.isSymbolicLink == true { continue }
            guard info.isRegularFile == true, ["txt", "md"].contains(file.pathExtension.lowercased()) else { continue }
            let relative = Array(file.pathComponents.suffix(entries.level))
            let legacy = relative.count == 2 && relative[0].range(of: #"^\d{4}-\d{2}-\d{2}$"#, options: .regularExpression) != nil
            let nested = relative.count == 4 && relative[1].range(of: #"^\d{4}-\d{2}-\d{2}$"#, options: .regularExpression) != nil && relative[2].hasPrefix("From ")
            guard legacy || nested, let text = try? String(contentsOf: file, encoding: .utf8),
                  let first = text.split(separator: "\n", maxSplits: 1).first, first.hasPrefix("邮件编号：") else { continue }
            let uid = first.dropFirst("邮件编号：".count).trimmingCharacters(in: .whitespaces)
            guard !uid.isEmpty, uid.allSatisfy(\.isNumber) else { continue }
            result.append(ReportFile(url: file, relative: relative))
            let metadata = file.deletingPathExtension().appendingPathExtension("mail.json")
            if let properties = try? metadata.resourceValues(forKeys: keys), properties.isRegularFile == true,
               properties.isSymbolicLink != true {
                result.append(ReportFile(url: metadata, relative: Array(relative.dropLast()) + [metadata.lastPathComponent]))
            }
        }
        return result
    }
    private static func removeEmptyReportParents(_ files: [ReportFile], root: URL) throws {
        let fm = FileManager.default
        for file in files {
            var parent = file.url.deletingLastPathComponent()
            // The relative depth prevents deleting root even if /tmp canonicalizes
            // to /private/tmp in the enumerator's returned URLs.
            for _ in 0..<max(0, file.relative.count - 1) {
                guard fm.fileExists(atPath: parent.path), try fm.contentsOfDirectory(atPath: parent.path).isEmpty else { break }
                try fm.removeItem(at: parent)
                parent.deleteLastPathComponent()
            }
        }
    }
    /// Never remove the user-selected root, unrelated files or symlink destinations.
    static func removeReports(in root: URL) throws {
        let files = try reportFiles(in: root)
        for file in files { try FileManager.default.removeItem(at: file.url) }
        try removeEmptyReportParents(files, root: root)
    }
    /// Used when reports share the application data root. Move only recognized
    /// readable report files, preserving their account/date/sender paths.
    /// Call metadataForPreservedReports first to retain original messages privately.
    static func preserveReportFiles(in root: URL, to destination: URL) throws {
        let fm = FileManager.default
        let files = try reportFiles(in: root).filter { ["md", "txt"].contains($0.url.pathExtension.lowercased()) }
        let destinations = files.map { file in file.relative.reduce(destination) { $0.appendingPathComponent($1) } }
        for target in destinations where fm.fileExists(atPath: target.path) { throw CocoaError(.fileWriteFileExists) }
        for (file, target) in zip(files, destinations) {
            try fm.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            try fm.moveItem(at: file.url, to: target)
        }
        try removeEmptyReportParents(files, root: root)
    }
    /// Retain only metadata belonging to recognized reports, including legacy
    /// sidecars. Never move implementation files into the readable report tree.
    static func metadataForPreservedReports(in root: URL, base: URL, relocatedTo destination: URL? = nil) throws -> [String: Data] {
        let fm = FileManager.default
        var retained: [String: Data] = [:]
        for file in try reportFiles(in: root) where ["md", "txt"].contains(file.url.pathExtension.lowercased()) {
            let internalURL = ReportMetadata.location(for: file.url, base: base)
            let legacy = file.url.deletingPathExtension().appendingPathExtension("mail.json")
            let source = ReportMetadata.exists(at: internalURL) ? internalURL : legacy
            guard ReportMetadata.exists(at: source) else { continue }
            let bytes = try Data(contentsOf: source)
            let first = try String(contentsOf: file.url, encoding: .utf8).split(separator: "\n", maxSplits: 1).first ?? ""
            let uid = first.dropFirst("邮件编号：".count).trimmingCharacters(in: .whitespaces)
            guard let value = try JSONSerialization.jsonObject(with: bytes) as? NSDictionary,
                  String(describing: value["uid"] ?? "") == uid else {
                throw CocoaError(.fileReadCorruptFile)
            }
            if source == internalURL, ReportMetadata.exists(at: legacy) {
                guard let old = try JSONSerialization.jsonObject(with: Data(contentsOf: legacy)) as? NSDictionary,
                      value.isEqual(old) else { throw CocoaError(.fileWriteFileExists) }
            }
            try fm.createDirectory(at: internalURL.deletingLastPathComponent(), withIntermediateDirectories: true,
                                   attributes: [.posixPermissions: 0o700])
            if source != internalURL {
                try bytes.write(to: internalURL, options: .atomic)
                try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: internalURL.path)
                guard try Data(contentsOf: internalURL) == bytes else { throw CocoaError(.fileWriteUnknown) }
            }
            // The internal copy has been verified before removing any legacy file.
            if ReportMetadata.exists(at: legacy) { try fm.removeItem(at: legacy) }
            let report = destination.map { root in file.relative.reduce(root) { $0.appendingPathComponent($1) } } ?? file.url
            retained[ReportMetadata.location(for: report, base: base).lastPathComponent] = bytes
        }
        return retained
    }
    static func workspaceItemsForUninstall(base: URL, bundle: URL) throws -> [URL] {
        let fm = FileManager.default
        let manifest = base.appendingPathComponent("mail_agent_workspace.json")
        guard fm.fileExists(atPath: manifest.path) else { return [] }
        guard try manifest.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink != true else {
            throw CocoaError(.fileReadInvalidFileName)
        }
        struct WorkspaceManifest: Decodable {
            let path: String
            let owned_entries: [String]?
        }
        let state = try JSONDecoder().decode(WorkspaceManifest.self, from: Data(contentsOf: manifest))
        let root = URL(fileURLWithPath: state.path).standardizedFileURL
        let resolved = root.resolvingSymlinksInPath()
        let protected = [base, bundle].map { $0.standardizedFileURL.resolvingSymlinksInPath().path }
        guard state.path.hasPrefix("/"), root.path != "/", root.path == resolved.path,
              !protected.contains(where: { root.path == $0 || root.path.hasPrefix($0 + "/") || $0.hasPrefix(root.path + "/") }) else {
            throw MailCredentials.Failure(MA("请先将工作区迁移到独立文件夹，再卸载。", "Move the workspace to a separate folder before uninstalling.", "Mueve el espacio de trabajo a una carpeta independiente antes de desinstalar."))
        }
        return try Set(state.owned_entries ?? []).sorted().compactMap { name in
            guard !name.isEmpty, name != ".", name != "..", !name.contains("/"), !name.contains("\0") else {
                throw CocoaError(.fileReadInvalidFileName)
            }
            let item = root.appendingPathComponent(name)
            guard fm.fileExists(atPath: item.path) else { return nil }
            guard try item.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink != true else {
                throw CocoaError(.fileReadInvalidFileName)
            }
            return item
        }
    }

    static func removeUserData(base: URL, preserving settings: MailSettings?,
                               preservingReportMetadata metadata: [String: Data] = [:], preservingMailAgent: Bool = false) throws {
        let fm = FileManager.default
        // Encode before deleting anything, so invalid settings cannot cause partial preservation.
        let bytes = try settings.map { try JSONEncoder().encode($0) }
        guard metadata.keys.allSatisfy({ $0.range(of: #"^[a-f0-9]{64}\.json$"#, options: .regularExpression) != nil }) else {
            throw CocoaError(.fileWriteInvalidFileName)
        }
        if fm.fileExists(atPath: base.path) {
            for item in try fm.contentsOfDirectory(at: base, includingPropertiesForKeys: nil) {
                let name = item.lastPathComponent
                if !metadata.isEmpty && name == "original_eml" { continue }
                if (settings != nil || preservingMailAgent) && name == "eml_templates" { continue }
                if settings != nil && name == "mail_agent_rules.json" { continue }
                if preservingMailAgent && name == "mail_agent_workspace.json" { continue }
                if preservingMailAgent && name == "mail_agent",
                   try item.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey]).isSymbolicLink != true,
                   try item.resourceValues(forKeys: [.isDirectoryKey]).isDirectory == true {
                    for child in try fm.contentsOfDirectory(at: item, includingPropertiesForKeys: nil)
                    where child.lastPathComponent != "conversations" {
                        try fm.trashItem(at: child, resultingItemURL: nil)
                    }
                } else {
                    try fm.trashItem(at: item, resultingItemURL: nil)
                }
            }
            if (try fm.contentsOfDirectory(atPath: base.path)).isEmpty { try fm.removeItem(at: base) }
        }
        if bytes != nil || !metadata.isEmpty {
            try fm.createDirectory(at: base, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        }
        if let bytes {
            try bytes.write(to: base.appendingPathComponent("settings.json"), options: .atomic)
            try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: base.appendingPathComponent("settings.json").path)
        }
        if !metadata.isEmpty {
            let folder = base.appendingPathComponent("report_metadata")
            try fm.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            for (name, bytes) in metadata {
                let target = folder.appendingPathComponent(name)
                try bytes.write(to: target, options: .atomic)
                try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: target.path)
            }
        }
    }
}
