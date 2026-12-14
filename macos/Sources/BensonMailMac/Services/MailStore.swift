import AppKit
import SwiftUI

@MainActor
final class MailStore: ObservableObject {
    static let shared = MailStore()
    let base: URL
    let isTest: Bool
    var uninstalling = false
    var updating = false
    lazy var reportConversation = ReportConversationStore(base: base, offline: isTest)
    lazy var settingsDraft = SettingsDraft(store: self)
    lazy var assistantTools = AssistantTools(base: base, offline: isTest)
    @Published var reportTreeLevels = ReportTree.defaultLevels
    private struct MailAgentReportTree: Decodable { let levels: [ReportTree.Dimension] }
    @Published var agentReviewRequest = UUID()
    @Published var workspacePage: WorkspacePage = .reports
    @Published var settings = MailSettings()
    @Published var status = ServiceStatus() { didSet { presentStatusError(previous: oldValue) } }
    @Published var reports: [Report] = [] { didSet { filteredReportCache = nil } }
    @Published var selected: Report?
    @Published var reportText = ""
    @Published var problem: String? { didSet { if !isTest, let problem { ErrorPresentation.shared.show(T(problem)) } } }
    @Published var working = false
    @Published var checkRequested = false
    @Published var checkFeedback = ""
    @Published var mailAccount = ""
    @Published var needsAccountSetup = false
    @Published var savingAccount = false
    @Published var testingMailbox = false
    @Published var mailboxTestResult = ""
    struct MailboxTestRow: Identifiable {
        let id: String
        let address: String
        var result: String?
    }
    @Published private(set) var mailboxTestRows: [MailboxTestRow] = []
    private var requestedAfterCheck: String?
    private var requestTime: Date?
    @Published var loginEnabled = false
    @Published var alive = false
    @Published var filter = ReportFilter() { didSet { filteredReportCache = nil } }
    @Published var dateFilterEnabled = false { didSet { filteredReportCache = nil } }
    @Published var fromDate = Calendar.current.date(byAdding: .day, value: -7, to: Date()) ?? Date() { didSet { filteredReportCache = nil } }
    @Published var toDate = Date() { didSet { filteredReportCache = nil } }
    private var timer: Timer?
    private enum PollStamp: Equatable {
        case missing
        case present(modified: Date?, size: NSNumber?, inode: NSNumber?)
    }
    private var pollStamps: [URL: PollStamp] = [:]
    private var lastPollAudit = Date.distantPast
    private var lastSettingsBytes: Data?
    private var lastStatusBytes: Data?
    private var lastScan = Date.distantPast
    private var scanning = false
    private var reportMigrationPending = false
    private var reportMigrationStarted = false
    var settingsURL: URL { base.appendingPathComponent("settings.json") }
    var data: URL { base.appendingPathComponent("mail_watch") }
    var output: URL { URL(fileURLWithPath: settings.output_dir) }
    var loginURL: URL { FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/LaunchAgents/com.benson.mail-ui.plist") }
    private var filteredReportCache: [Report]?
    var filteredReports: [Report] {
        if let cached = filteredReportCache { return cached }
        var value = filter
        if dateFilterEnabled {
            value.fromDay = dayString(fromDate); value.toDay = dayString(toDate)
        }
        let result = reports.filter { value.matches($0) }
        filteredReportCache = result
        return result
    }
    var senders: [String] { Array(Set(reports.map(\.sender).filter { !$0.isEmpty })).sorted() }
    private static let dayFormatter: DateFormatter = {
        let formatter = DateFormatter(); formatter.calendar = Calendar(identifier: .gregorian)
        formatter.locale = Locale(identifier: "en_US_POSIX"); formatter.timeZone = TimeZone(identifier: "Asia/Shanghai")
        formatter.dateFormat = "yyyy-MM-dd"; return formatter
    }()
    func dayString(_ date: Date) -> String { Self.dayFormatter.string(from: date) }
    static func shouldHoldReportsForMigration(isTest: Bool, home: URL) -> Bool {
        !isTest && !ServiceInstaller.reportMigrationCompleted(home: home)
    }
    func resetFilters() { filter = ReportFilter(); dateFilterEnabled = false; reconcileSelection() }
    func reconcileSelection() {
        let visible = filteredReports
        if let selected, let updated = visible.first(where: { $0.id == selected.id }) { select(updated); return }
        if let first = visible.first { select(first) } else { selected = nil; reportText = "" }
    }
    private func presentStatusError(previous: ServiceStatus) {
        guard !isTest else { return }
        if let error = status.error, !error.isEmpty {
            ErrorPresentation.shared.show(T(error), recurringFailure: true)
        } else if status.phase == "idle", status.last_check != previous.last_check {
            ErrorPresentation.shared.resetRecurring()
        }
    }
    func showStatusError() {
        guard !isTest, let error = status.error else { return }
        ErrorPresentation.shared.show(T(error))
    }
    var statusTitle: String {
        if !settings.enabled { return status.phase == "analyzing" ? "暂停中 · 正在完成当前邮件" : "已暂停" }
        if !alive { return "后台服务未运行" }
        switch status.phase {
        case "analyzing": return "正在分析新邮件"
        case "checking": return "正在检查邮箱"
        case "consent_required": return "Gmail 需要 AI 内容授权"
        case "error": return "需要检查连接"
        default: return "正在监听"
        }
    }
    var statusIcon: String { !settings.enabled ? "pause.circle.fill" : (!alive || status.error != nil ? "exclamationmark.circle.fill" : "checkmark.circle.fill") }
    var lastCheck: String {
        guard let raw = status.last_check, let date = Self.parseDate(raw) else { return "尚未检查" }
        return date.formatted(.dateTime.hour().minute().second().locale(Locale(identifier: AppLanguage.shared.localeIdentifier)))
    }
    var intervalLabel: String {
        settings.interval_seconds % 60 == 0 ? "每 \(settings.interval_seconds / 60) 分钟检查" : "每 \(settings.interval_seconds) 秒检查"
    }
    func setInterval(_ text: String) {
        guard let seconds = Int(text.trimmingCharacters(in: .whitespaces)), (10...86400).contains(seconds) else {
            problem = "请输入 10 到 86400 之间的整数秒数。"; return
        }
        let old = settings
        settings.interval_seconds = seconds
        do { try save() } catch { settings = old; problem = "检查间隔保存失败：\(error.localizedDescription)" }
    }
    nonisolated static func parseDate(_ raw: String) -> Date? {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return formatter.date(from: raw) ?? ISO8601DateFormatter().date(from: raw)
    }
    init() {
        let args = CommandLine.arguments
        isTest = args.contains("--self-test")
        if let index = args.firstIndex(of: "--fixture"), args.indices.contains(index + 1) {
            base = URL(fileURLWithPath: args[index + 1])
        } else {
            base = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Application Support/BensonMail")
        }
        if !isTest && !FileManager.default.fileExists(atPath: settingsURL.path) {
            settings.enabled = false
            do { try save() } catch { problem = "无法创建配置：\(error.localizedDescription)" }
        }
        // Load existing settings before migrating the new preference.
        reportMigrationPending = Self.shouldHoldReportsForMigration(isTest: isTest, home: base)
        refresh()
        if settings.ui_language == nil && AppLanguage.shared.canPersistInitialLanguage {
            settings.ui_language = AppLanguage.shared.code
            if !isTest { do { try save() } catch { problem = error.localizedDescription } }
        }
        if !isTest {
            mailAccount = settings.mailbox?.account ?? (settings.mailboxes == nil ? MailCredentials.account() ?? "" : "")
            needsAccountSetup = !settings.legal_documents_accepted || mailAccount.isEmpty || (settings.ai_provider == "api" &&
                (settings.api_base.isEmpty || settings.api_model.isEmpty))
            // Start the bundled paused service on fresh installs as well.
            startWorker()
        }
        timer = Timer.scheduledTimer(withTimeInterval: 1, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.refresh() }
        }
        timer?.tolerance = 0.2
    }
    private func pollFile(_ file: URL, audit: Bool, whenMissing: () -> Void = {}, apply: (Data) throws -> Void) {
        let stamp: PollStamp
        do {
            let attributes = try FileManager.default.attributesOfItem(atPath: file.path)
            stamp = .present(modified: attributes[.modificationDate] as? Date,
                             size: attributes[.size] as? NSNumber,
                             inode: attributes[.systemFileNumber] as? NSNumber)
        } catch let error as CocoaError where error.code == .fileNoSuchFile || error.code == .fileReadNoSuchFile {
            if pollStamps.updateValue(.missing, forKey: file) != .missing { whenMissing() }
            return
        } catch {
            return
        }
        guard audit || pollStamps[file] != stamp else { return }
        do {
            try apply(Data(contentsOf: file))
            pollStamps[file] = stamp
        } catch {
            // Retry incomplete writes on the next refresh, even when the file stamp stays the same.
            pollStamps.removeValue(forKey: file)
        }
    }

    func refresh() {
        let now = Date()
        let audit = now.timeIntervalSince(lastPollAudit) >= 60
        if audit { lastPollAudit = now }
        let layout = base.appendingPathComponent("mail_agent_report_tree.json")
        pollFile(layout, audit: audit, whenMissing: {
            if reportTreeLevels != ReportTree.defaultLevels { reportTreeLevels = ReportTree.defaultLevels }
        }) { bytes in
            let levels = try JSONDecoder().decode(MailAgentReportTree.self, from: bytes).levels
            let valid = Set(levels).count == levels.count ? levels : ReportTree.defaultLevels
            if reportTreeLevels != valid { reportTreeLevels = valid }
        }
        pollFile(settingsURL, audit: audit) { bytes in
            guard bytes != lastSettingsBytes else { return }
            let value = try JSONDecoder().decode(MailSettings.self, from: bytes)
            lastSettingsBytes = bytes; settings = value
            if let language = value.ui_language, language != AppLanguage.shared.code {
                AppLanguage.shared.applySettingsLanguage(language)
            }
        }
        let statusURL = data.appendingPathComponent("service.json")
        pollFile(statusURL, audit: audit) { bytes in
            guard bytes != lastStatusBytes else { return }
            let value = try JSONDecoder().decode(ServiceStatus.self, from: bytes)
            lastStatusBytes = bytes; status = value
        }
        if checkRequested {
            if status.last_check != requestedAfterCheck {
                checkRequested = false
                checkFeedback = status.error == nil ? "检查完成 · \(lastCheck)" : "检查遇到问题，请查看运行记录"
                requestTime = nil
            } else if status.phase == "checking" { checkFeedback = "正在检查邮箱…" }
            else if status.phase == "analyzing" { checkFeedback = "发现新邮件，正在分析…" }
            else if status.phase == "error", status.last_check == requestedAfterCheck {
                checkRequested = false
                requestTime = nil
                checkFeedback = "检查遇到问题，请查看运行记录后重试"
            }
            else if let requestTime, Date().timeIntervalSince(requestTime) > 200 {
                checkRequested = false; checkFeedback = "检查超时，请查看运行记录"
                self.requestTime = nil
            }
        }
        if let raw = status.heartbeat ?? status.last_check, let heartbeat = Self.parseDate(raw) {
            let current = Date().timeIntervalSince(heartbeat) < (status.phase == "analyzing" ? 1100 : (status.phase == "checking" ? 220 : 100))
            if alive != current { alive = current }
        } else if alive { alive = false }
        let login = FileManager.default.fileExists(atPath: loginURL.path)
        if loginEnabled != login { loginEnabled = login }
        if Date().timeIntervalSince(lastScan) > 8 { scanReports() }
    }
    func save() throws {
        try FileManager.default.createDirectory(at: base, withIntermediateDirectories: true)
        try JSONEncoder().encode(settings).write(to: settingsURL, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: settingsURL.path)
    }
    func saveAI(provider: String, base: String, model: String, key: String, harnessPath: String = "",
                codexPath: String? = nil, cliModel: String? = nil, cliReasoningEffort: String? = nil) throws {
        guard ["api", "codex", "deepseek_harness"].contains(provider) else { throw MailCredentials.Failure("请选择分析方式。") }
        let address = base.trimmingCharacters(in: .whitespacesAndNewlines)
        let modelName = model.trimmingCharacters(in: .whitespacesAndNewlines)
        if let cliModel, cliModel.count > 160 || cliModel.unicodeScalars.contains(where: { $0.value < 32 }) {
            throw MailCredentials.Failure(MA("CLI 模型名无效。", "Invalid CLI model name.", "Nombre de modelo CLI no válido."))
        }
        if let cliReasoningEffort {
            let available = provider == "codex" ? ["", "minimal", "low", "medium", "high", "xhigh", "max", "ultra"] : ["", "high", "max"]
            guard available.contains(cliReasoningEffort) else {
                throw MailCredentials.Failure(MA("思考等级无效。", "Invalid reasoning effort.", "Nivel de razonamiento no válido."))
            }
        }
        if provider == "api" {
            let destination = try MailCredentials.apiEndpoint(address)
            guard !modelName.isEmpty else { throw MailCredentials.Failure("请填写模型名。") }
            let secret = key.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !secret.isEmpty || (!isTest && MailCredentials.hasAPIKey(endpoint: destination)) else {
                throw MailCredentials.Failure("请填写此基础地址的 API Key。")
            }
            if !secret.isEmpty {
                guard !isTest else { throw MailCredentials.Failure("模拟测试不会写入真实钥匙串。") }
                try MailCredentials.save(address: destination, code: secret, serviceName: "BensonMail-AI-API", exactAccount: true)
            }
        }
        let old = settings
        settings.harness_path = harnessPath.trimmingCharacters(in: .whitespacesAndNewlines)
        if let codexPath { settings.codex_path = codexPath.trimmingCharacters(in: .whitespacesAndNewlines) }
        if let cliModel { settings.cli_model = cliModel.trimmingCharacters(in: .whitespacesAndNewlines) }
        if let cliReasoningEffort { settings.cli_reasoning_effort = cliReasoningEffort }
        settings.ai_provider = provider; settings.api_base = address; settings.api_model = modelName
        do { try save() } catch { settings = old; throw error }
    }
    @Published var testingAPI = false
    @Published var apiTestResult = ""
    func testAPI(completion: @escaping (String) -> Void) {
        guard !isTest else { completion("模拟测试不会请求真实 AI 服务。"); return }
        guard !testingAPI else { return }
        testingAPI = true; apiTestResult = "正在测试…"
        let executable = ServiceInstaller.worker
        let home = base.path
        Task {
            let result = await Task.detached {
                let process = Process()
                let errors = WorkerStderrCapture()
                defer { _ = errors.finish() }
                process.executableURL = executable
                process.arguments = ["--home", home, "--test-api"]
                let output = Pipe()
                process.standardOutput = output; process.standardError = errors.pipe
                do {
                    try process.run()
                    let bytes = output.fileHandleForReading.readDataToEndOfFile()
                    process.waitUntilExit()
                    let text = String(data: bytes, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                    if process.terminationStatus != 0 { return ((text.isEmpty ? T("AI 连接测试失败。") : text) + " " + WorkerDiagnostics.processExit(process) + errors.finish(), false) }
                    return (text, !text.isEmpty)
                } catch { return (T("无法启动连接测试，请检查后台组件。") + "\n" + WorkerDiagnostics.nativeError(error), false) }
            }.value
            testingAPI = false
            apiTestResult = result.0.isEmpty ? "AI 连接测试失败，请检查后台组件。" : result.0
            if !result.1 { ErrorPresentation.shared.show(T(apiTestResult)) }
            completion(apiTestResult)
        }
    }
    func testMailbox(identity: String? = nil) {
        guard !isTest, !testingMailbox else { return }
        testingMailbox = true; mailboxTestResult = "正在连接已保存的邮箱…"
        Task {
            mailboxTestResult = await runMailboxTest(identity: identity, presentFailure: true)
            testingMailbox = false
        }
    }

    func testAllMailboxes() {
        guard !isTest, !testingMailbox, !mailboxProfiles.isEmpty else { return }
        mailboxTestRows = mailboxProfiles.map {
            MailboxTestRow(id: $0.id, address: $0.connection.account)
        }
        testingMailbox = true
        let usesLegacyMailbox = settings.mailbox == nil && (settings.mailboxes?.isEmpty ?? true)
        Task {
            for index in mailboxTestRows.indices {
                let identity = usesLegacyMailbox ? nil : mailboxTestRows[index].id
                let result = await runMailboxTest(identity: identity)
                mailboxTestRows[index].result = result
            }
            testingMailbox = false
        }
    }

    private func runMailboxTest(identity: String?, presentFailure: Bool = false) async -> String {
        let executable = ServiceInstaller.worker
        let home = base.path
        let result = await Task.detached { () -> (String, Bool) in
            let process = Process()
            let errors = WorkerStderrCapture()
            defer { _ = errors.finish() }
            process.executableURL = executable
            process.arguments = ["--home", home, "--test-mail"] + (identity.map { [$0] } ?? [])
            let output = Pipe(); process.standardOutput = output; process.standardError = errors.pipe
            do {
                try process.run()
                let bytes = output.fileHandleForReading.readDataToEndOfFile()
                process.waitUntilExit()
                let text = String(data: bytes, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                if process.terminationStatus != 0 { return ((text.isEmpty ? T("无法读取测试结果。") : text) + " " + WorkerDiagnostics.processExit(process) + errors.finish(), false) }
                return (text.isEmpty ? T("无法读取测试结果。") : text, !text.isEmpty)
            } catch { return (T("无法启动邮箱连接测试，请重新安装完整应用。") + "\n" + WorkerDiagnostics.nativeError(error), false) }
        }.value
        if presentFailure && !result.1 { ErrorPresentation.shared.show(result.0) }
        return result.0
    }

    var mailboxProfiles: [MailboxProfile] {
        if let profiles = settings.mailboxes { return profiles }
        var legacy = settings.mailbox ?? MailConnection()
        legacy.account = mailAccount
        return legacy.account.isEmpty ? [] : [MailboxProfile(connection: legacy)]
    }
    func selectMailbox(_ id: String) {
        guard let profile = mailboxProfiles.first(where: { $0.id == id }) else { return }
        let old = settings
        settings.mailbox = profile.connection
        settings.active_mailbox_id = profile.connection.account
        do { try save(); mailAccount = profile.connection.account }
        catch { settings = old; problem = error.localizedDescription }
    }
    func setMailboxEnabled(_ id: String, enabled: Bool) {
        var profiles = mailboxProfiles
        guard let index = profiles.firstIndex(where: { $0.id == id }) else { return }
        profiles[index].enabled = enabled
        let old = settings
        settings.mailboxes = profiles
        do {
            try save()
            try FileManager.default.createDirectory(at: data, withIntermediateDirectories: true)
            try Data().write(to: data.appendingPathComponent("check.request"), options: .atomic)
        } catch { settings = old; problem = error.localizedDescription }
    }
    func removeMailbox(_ id: String) {
        guard !settings.enabled, !["checking", "analyzing"].contains(status.phase) else {
            problem = "请先暂停全部监听，等待当前处理完成后再移除邮箱。"; return
        }
        let old = settings
        settings.mailboxes = mailboxProfiles.filter { $0.id != id }
        if settings.mailbox?.identity == id { settings.mailbox = settings.mailboxes?.first?.connection }
        do { try save(); mailAccount = settings.mailbox?.account ?? "" }
        catch { settings = old; problem = error.localizedDescription }
    }
    func saveAccount(address raw: String, code rawCode: String, connection proposed: MailConnection? = nil,
                     adding: Bool = false, completion: @escaping (Result<Void, Error>) -> Void) {
        let address = raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let code = rawCode.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !isTest else { completion(.failure(MailCredentials.Failure("模拟测试不会修改真实钥匙串。"))); return }
        var previous = settings.mailbox ?? MailConnection()
        previous.account = mailAccount
        var next = proposed ?? previous
        next.account = address
        do { next = try next.validated() }
        catch { completion(.failure(error)); return }
        let switching = adding || (!mailAccount.isEmpty && previous.identity != next.identity)
        do { try MailCredentials.validate(address: address, code: code, existing: switching ? nil : mailAccount) }
        catch { completion(.failure(error)); return }
        do { try MailOAuthLogin.validateCredential(code, connection: next, previous: switching ? nil : previous) }
        catch { completion(.failure(error)); return }
        if settings.enabled || status.phase == "checking" || status.phase == "analyzing" || checkRequested {
            completion(.failure(MailCredentials.Failure("请先暂停全部监听，等当前邮件处理完成后再编辑或添加邮箱。"))); return
        }
        savingAccount = true
        Task {
            let originalSettings = settings
            do {
                var profiles = mailboxProfiles
                if profiles.contains(where: { $0.id == next.identity && (adding || $0.id != previous.identity) }) {
                    throw MailCredentials.Failure("此邮箱连接已经添加，请从账号列表中选择。")
                }
                let legacyState = data.appendingPathComponent("state.json")
                if !mailAccount.isEmpty, let bytes = try? Data(contentsOf: legacyState),
                   var value = try? JSONSerialization.jsonObject(with: bytes) as? [String: Any],
                   value["mailbox_key"] == nil {
                    value["mailbox_key"] = previous.identity
                    try JSONSerialization.data(withJSONObject: value).write(to: legacyState, options: .atomic)
                }
                if !code.isEmpty {
                    next.secret_service = MailCredentials.mailboxService
                    next.secret_account = next.identity
                    try MailCredentials.save(address: next.secret_account, code: code, serviceName: next.secret_service, exactAccount: true)
                } else {
                    next.secret_service = previous.secret_service
                    next.secret_account = previous.secret_account
                }
                settings.mailbox = next
                let wasEnabled = adding ? true : (profiles.first(where: { $0.id == previous.identity })?.enabled ?? true)
                if !adding { profiles.removeAll { $0.id == previous.identity } }
                profiles.append(MailboxProfile(connection: next, enabled: wasEnabled))
                settings.mailboxes = profiles
                try save()
                mailAccount = address
                startWorker()
                savingAccount = false
                completion(.success(()))
            } catch {
                settings = originalSettings
                savingAccount = false
                startWorker()
                completion(.failure(error))
            }
        }
    }
    func toggle() {
        if !settings.enabled && !isTest && (mailAccount.isEmpty ||
            (settings.ai_provider == "api" && (settings.api_base.isEmpty || settings.api_model.isEmpty))) {
            needsAccountSetup = true
            return
        }
        let old = settings
        settings.enabled.toggle()
        do {
            try save()
            if settings.enabled { startWorker() }
        } catch { settings = old; problem = "无法保存监听设置：\(error.localizedDescription)" }
    }
    func completeAccountSetup() {
        settingsDraft.reload()
        needsAccountSetup = false
    }
    func acceptLegalDocuments() {
        settings.legal_documents_accepted = true
        do {
            try save()
            needsAccountSetup = mailAccount.isEmpty || (settings.ai_provider == "api" &&
                (settings.api_base.isEmpty || settings.api_model.isEmpty))
        } catch { settings.legal_documents_accepted = false; problem = "无法保存同意记录：\(error.localizedDescription)" }
    }
    var notificationsAllowed: Bool { settings.notifications_enabled && !settings.quiet_hours.contains() }
    func toggleNotifications() {
        let previous = settings
        settings.notifications_enabled.toggle()
        do { try save() } catch { settings = previous; problem = error.localizedDescription }
    }
    func saveQuietHours(_ value: QuietHours) {
        let previous = settings
        settings.quiet_hours = value
        do { try save() } catch { settings = previous; problem = error.localizedDescription }
    }
    func pauseForUpdate() throws -> Bool {
        let wasEnabled = settings.enabled
        settings.enabled = false
        do { try save() } catch { settings.enabled = wasEnabled; throw error }
        return wasEnabled
    }
    func restoreAfterUpdate(_ enabled: Bool) throws {
        settings.enabled = enabled
        try save()
    }
    func prepareForExit() throws {
        let old = settings
        settings.enabled = false
        do { try save() }
        catch { settings = old; throw error }
    }
    func checkNow() {
        guard settings.enabled, !checkRequested else { return }
        if !isTest { ErrorPresentation.shared.resetRecurring() }
        do {
            try FileManager.default.createDirectory(at: data, withIntermediateDirectories: true)
            try Data().write(to: data.appendingPathComponent("check.request"), options: .atomic)
            requestedAfterCheck = status.last_check
            requestTime = Date()
            checkRequested = true
            checkFeedback = "已请求检查，正在连接邮箱…"
            if !alive { startWorker() }
        } catch { problem = "无法请求检查：\(error.localizedDescription)" }
    }
    func startWorker() {
        guard !isTest else { return }
        working = true
        let migrate = !reportMigrationStarted && !ServiceInstaller.reportMigrationCompleted(home: base)
        if migrate { reportMigrationStarted = true }
        Task {
            let home = base
            let worker = ServiceInstaller.worker
            let result = await Task.detached { () -> (String?, String?) in
                var migrationError: String?
                if migrate {
                    do {
                        let process = Process(), output = Pipe()
                        let stderr = WorkerStderrCapture()
                        defer { _ = stderr.finish() }
                        process.executableURL = worker
                        process.arguments = ["--home", home.path, "--migrate-reports"]
                        process.standardOutput = output; process.standardError = stderr.pipe
                        try process.run()
                        let bytes = output.fileHandleForReading.readDataToEndOfFile()
                        process.waitUntilExit()
                        let reply = (try? JSONSerialization.jsonObject(with: bytes)) as? [String: Any]
                        let errors = reply?["errors"] as? [[String: Any]] ?? []
                        if process.terminationStatus != 0 || reply?["ok"] as? Bool != true || !errors.isEmpty {
                            let message = WorkerDiagnostics.message(reply ?? [:], fallback: T("报告目录整理失败，原报告仍保留；请检查运行记录。"))
                            migrationError = message + " " + WorkerDiagnostics.processExit(process) + stderr.finish()
                        }
                    } catch {
                        migrationError = T("报告目录整理失败，原报告仍保留；请检查运行记录。") + "\n" + WorkerDiagnostics.nativeError(error)
                    }
                }
                do { try ServiceInstaller.launch(base: home); return (migrationError, nil) }
                catch { return (migrationError, error.localizedDescription) }
            }.value
            if migrate { reportMigrationPending = false; scanReports() }
            working = false
            if let failure = result.1 ?? result.0 { problem = failure }
        }
    }
    nonisolated static func run(_ executable: String, _ arguments: [String]) -> Int32 {
        let process = Process(); process.executableURL = URL(fileURLWithPath: executable); process.arguments = arguments
        process.standardOutput = FileHandle.nullDevice; process.standardError = FileHandle.nullDevice
        do { try process.run(); process.waitUntilExit(); return process.terminationStatus } catch { return -1 }
    }
    func scanReports() {
        guard !scanning, !reportMigrationPending else { return }
        scanning = true
        lastScan = Date()
        let directory = output
        let metadataDirectory = data
        let cached = Dictionary(uniqueKeysWithValues: reports.map { ($0.id, $0) })
        Task {
            let found = await Task.detached { ReportIndex.reports(in: directory, data: metadataDirectory, cached: cached) }.value
            scanning = false
            guard output == directory else { scanReports(); return }
            let unchanged = reports.count == found.count && zip(reports, found).allSatisfy {
                $0.id == $1.id && $0.modified == $1.modified && $0.metadataModified == $1.metadataModified
            }
            if !unchanged {
                reports = found
                reconcileSelection()
                let prepared = Array(found.prefix(32))
                Task.detached(priority: .utility) { MarkdownDocument.prepareReports(prepared) }
            }
        }
    }
    func select(_ report: Report) {
        let changed = selected?.id != report.id || selected?.modified != report.modified
        selected = report
        reportText = report.text.isEmpty ? "报告无法读取，请检查文件权限。" : report.text
        if changed, let index = reports.firstIndex(where: { $0.id == report.id }) {
            let neighbors = Array(reports[max(0, index - 4)..<min(reports.count, index + 5)])
            Task.detached(priority: .utility) { MarkdownDocument.prepareReports(neighbors) }
        }
    }
    func applyRegeneratedReport(_ originalPath: String, url: URL, text: String) {
        guard let original = reports.first(where: { $0.id == originalPath }) else { return }
        let stamp = (try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate ?? Date()
        let updated = Report(url: url, modified: stamp, metadataModified: original.metadataModified,
            sender: original.sender, body: original.body, attachmentNames: original.attachmentNames,
            hasAttachments: original.hasAttachments, text: text, subject: original.subject, receivedAt: original.receivedAt,
            mailboxAccount: original.mailboxAccount, originalMessageAvailable: original.originalMessageAvailable)
        reports = reports.map { $0.id == originalPath ? updated : $0 }
        if selected?.id == originalPath { select(updated) }
    }
    func openFolder() {
        do { try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true); NSWorkspace.shared.open(output) }
        catch { problem = "无法打开保存文件夹：\(error.localizedDescription)" }
    }
    func chooseFolder() {
        let panel = NSOpenPanel(); panel.title = T("选择邮件报告保存文件夹"); panel.canChooseFiles = false
        panel.canChooseDirectories = true; panel.canCreateDirectories = true; panel.allowsMultipleSelection = false
        panel.directoryURL = output; panel.prompt = T("选择此文件夹")
        panel.begin { [weak self] response in
            guard response == .OK, let url = panel.url, let self else { return }
            let old = self.settings
            do {
                try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
                guard FileManager.default.isWritableFile(atPath: url.path) else { throw CocoaError(.fileWriteNoPermission) }
                self.settings.output_dir = url.path; try self.save()
                self.selected = nil; self.reportText = ""; self.scanReports()
            } catch { self.settings = old; self.problem = "无法使用此文件夹：\(error.localizedDescription)" }
        }
    }
    func writeLoginSetting(_ enabled: Bool) throws {
        guard !isTest else { return }
        if enabled {
            let value: [String: Any] = ["Label": "com.benson.mail-ui", "ProgramArguments": ["/usr/bin/open", "-g", Bundle.main.bundlePath, "--args", "--background"], "RunAtLoad": true]
            try FileManager.default.createDirectory(at: loginURL.deletingLastPathComponent(), withIntermediateDirectories: true)
            try PropertyListSerialization.data(fromPropertyList: value, format: .xml, options: 0).write(to: loginURL, options: .atomic)
        } else if FileManager.default.fileExists(atPath: loginURL.path) { try FileManager.default.removeItem(at: loginURL) }
    }
    func setLogin(_ enabled: Bool) {
        guard !isTest else { return }
        do {
            if enabled {
                let value: [String: Any] = ["Label": "com.benson.mail-ui", "ProgramArguments": ["/usr/bin/open", "-g", Bundle.main.bundlePath, "--args", "--background"], "RunAtLoad": true]
                try FileManager.default.createDirectory(at: loginURL.deletingLastPathComponent(), withIntermediateDirectories: true)
                try PropertyListSerialization.data(fromPropertyList: value, format: .xml, options: 0).write(to: loginURL, options: .atomic)
            } else if FileManager.default.fileExists(atPath: loginURL.path) { try FileManager.default.removeItem(at: loginURL) }
            loginEnabled = enabled
        } catch { problem = "无法保存登录启动设置：\(error.localizedDescription)" }
    }
}
