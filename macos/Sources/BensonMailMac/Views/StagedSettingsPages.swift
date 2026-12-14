import SwiftUI
import AppKit

private typealias StagedState<Value> = SwiftUI.State<Value>

struct StagedSettingsPage: View {
    @StagedState private var showMailboxTests = false
    @StagedState private var showRuntimeLog = false
    @StagedState private var runtimeLogText = ""
    @StagedState private var showUsage = false
    @StagedState private var showAgentNotes = false
    @StagedState private var showHistory = false
    @StagedState private var newMailbox: SettingsDraft?
    @StagedState private var removingMailboxID: String?
    @ObservedObject var store: MailStore
    @ObservedObject var draft: SettingsDraft
    @ObservedObject private var language = AppLanguage.shared
    let page: WorkspacePage
    private var approvalActions: [(String, String)] { [
        ("send", MA("发送邮件", "Send email", "Enviar correo")),
        ("trash", MA("将邮箱原件移到垃圾箱", "Move mailbox originals to Trash", "Mover mensajes originales a la papelera")),
        ("report_trash", MA("将本地邮件报告移到废纸篓", "Move local reports to Trash", "Mover informes locales a la papelera")),
        ("report_grouping", MA("修改报告树", "Update report tree", "Actualizar árbol de informes")),
        ("workspace_save", MA("保存文件到工作区", "Save files to workspace", "Guardar archivos en el espacio de trabajo")),
        ("workspace_generate", MA("生成文件", "Generate file", "Generar archivo")),
        ("workspace_edit", MA("编辑工作区文件", "Edit workspace file", "Editar archivo")),
        ("workspace_create", MA("新建工作区文件夹", "Create workspace folder", "Crear carpeta")),
        ("workspace_rename", MA("移动或重命名工作区项目", "Move or rename workspace item", "Mover o renombrar elemento")),
        ("workspace_delete", MA("删除工作区项目", "Delete workspace item", "Eliminar elemento")),
        ("incoming_rule", MA("修改来信规则", "Update incoming rules", "Actualizar reglas")),
        ("app_setting", MA("修改设置", "Update settings", "Actualizar configuración")),
    ] }
    private func newestRuntimeLog() -> String {
        let url = store.base.appendingPathComponent("daemon.log")
        guard let content = try? String(contentsOf: url, encoding: .utf8) else { return "" }
        var entries: [String] = []
        for line in content.split(separator: "\n", omittingEmptySubsequences: false) {
            if entries.isEmpty || line.range(of: #"^\d{4}-\d{2}-\d{2}T"#, options: .regularExpression) != nil {
                entries.append(String(line))
            } else {
                entries[entries.count - 1] += "\n" + line
            }
        }
        return entries.suffix(500).reversed().joined(separator: "\n").trimmingCharacters(in: .whitespacesAndNewlines)
    }
    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(spacing: 18) {
                    switch page {
                    case .mailbox: mailbox
                    case .ai: ai
                    case .general: general
                    case .reports, .mailAgent: EmptyView()
                    }
                }.padding(20)
            }
            Divider()
            HStack {
                Button(T(draft.saving ? "正在保存…" : "保存")) { Task { await draft.save(page) } }
                    .buttonStyle(.borderedProminent).disabled(draft.saving || !draft.dirty(page))
                    .accessibilityIdentifier("settings-page-save-" + page.id)
                if draft.dirty(page) { Text(T("有未保存的设置")).font(.callout).foregroundStyle(.orange).accessibilityIdentifier("settings-page-dirty") }
                Spacer()
                if !draft.message.isEmpty { Text(T(draft.message)).font(.callout).textSelection(.enabled) }
            }.padding(18)
        }.textFieldStyle(.roundedBorder).disabled(draft.saving)
        .sheet(isPresented: $showUsage) { UsageSettingsView(store: store) }
        .alert(T("移除此邮箱？历史报告会保留。"),
               isPresented: Binding(get: { removingMailboxID != nil }, set: { if !$0 { removingMailboxID = nil } })) {
            Button(T("取消"), role: .cancel) { removingMailboxID = nil }
            Button(T("移除"), role: .destructive) {
                if let id = removingMailboxID {
                    draft.accounts.removeAll { $0.id == id }
                    if draft.selected == id { draft.selected = draft.accounts.first?.id ?? "" }
                }
                removingMailboxID = nil
            }
        }
        .sheet(isPresented: Binding(get: { newMailbox != nil }, set: { if !$0 { newMailbox = nil } })) {
            if let isolated = newMailbox {
            NewMailboxSheet(store: store, isolated: isolated) { row in
                draft.accounts.append(row)
                draft.selected = row.id
                newMailbox = nil
            }
            }
        }
    }
    private var mailboxTestsTitle: String {
        MA("一键测试、授权钥匙串", "Test All and Authorize Keychain", "Probar todo y autorizar el llavero")
    }

    private var mailboxTestsSheet: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(mailboxTestsTitle).font(.title2.bold())
            Text(MA("如果 macOS 弹出钥匙串提示，请选择允许访问。", "If macOS prompts for Keychain access, choose Allow.", "Si macOS solicita acceso al llavero, selecciona Permitir."))
                .foregroundStyle(.secondary)
            List(store.mailboxTestRows) { row in
                VStack(alignment: .leading, spacing: 5) {
                    Text(row.address).font(.headline)
                    Text(row.result.map { T($0) } ?? MA("等待测试结果…", "Waiting for the test result…", "Esperando el resultado…"))
                        .textSelection(.enabled)
                }.padding(.vertical, 4)
            }
            HStack {
                if store.testingMailbox { ProgressView().controlSize(.small) }
                Spacer()
                Button(T("关闭")) { showMailboxTests = false }.disabled(store.testingMailbox)
            }
        }
        .padding(20).frame(width: 600, height: 420)
        .interactiveDismissDisabled(store.testingMailbox)
    }

    private var mailbox: some View {
        Group {
            WorkspaceCard("管理邮箱") {
                Picker(T("已添加的邮箱"), selection: $draft.selected) {
                    ForEach(draft.accounts) { account in Text(account.connection.account.isEmpty ? T("正在添加新邮箱") : account.connection.account).tag(account.id) }
                }
                HStack {
                    Button(T("添加邮箱")) {
                        let isolated = SettingsDraft(store: store)
                        isolated.accounts = []
                        isolated.addAccount()
                        newMailbox = isolated
                    }
                    Button(mailboxTestsTitle) {
                        store.testAllMailboxes()
                        showMailboxTests = true
                    }
                    .disabled(draft.dirty(.mailbox) || store.testingMailbox || store.mailboxProfiles.isEmpty || store.isTest)
                    .accessibilityIdentifier("settings-test-all-mailboxes")
                    .sheet(isPresented: $showMailboxTests) { mailboxTestsSheet }
                    if let index = draft.accounts.firstIndex(where: { $0.id == draft.selected }) {
                        Button(T("移除此邮箱"), role: .destructive) { removingMailboxID = draft.accounts[index].id }
                    }
                }
                if let index = draft.accounts.firstIndex(where: { $0.id == draft.selected }) {
                    StagedAccountFields(account: $draft.accounts[index]) { gmailTrash in
                        try await draft.signInMailbox(id: draft.accounts[index].id, gmailTrash: gmailTrash)
                    }
                    if draft.accounts[index].connection.mail_provider == "gmail" {
                        Toggle(T("我同意将 Gmail 邮件正文及可读取的附件文字发送给我选择的 AI 服务，用于自动总结、手动提问和生成回复草稿；我可以随时取消此同意。"), isOn: $draft.accounts[index].connection.gmail_ai_consent)
                            .font(.callout)
                            .accessibilityIdentifier("gmail-ai-sharing-consent")
                    }
                }
                Text(T("凭据保存在系统钥匙串。更换账号、服务器、登录用户名或文件夹前，请先暂停监听；旧报告保留。"))
                    .font(.caption).foregroundStyle(.secondary)
                if store.testingMailbox { ProgressView().controlSize(.small) }
                Button(store.testingMailbox ? T("正在测试…") : T("测试邮箱连接")) {
                    store.testMailbox(identity: draft.accounts.first(where: { $0.id == draft.selected })?.connection.identity)
                }
                    .disabled(draft.dirty(.mailbox) || store.testingMailbox || store.mailAccount.isEmpty)
                    .accessibilityIdentifier("settings-test-mailbox")
                if !store.mailboxTestResult.isEmpty { Text(T(store.mailboxTestResult)).textSelection(.enabled).font(.caption) }
                if draft.dirty(.mailbox) { Text(T("请先保存设置，再测试连接。")).font(.caption).foregroundStyle(.secondary) }
            }
            WorkspaceCard("屏蔽邮件") { SenderPolicyView(store: store, staged: draft).id(draft.generation) }
            WorkspaceCard("检查与报告") {
                HStack {
                    Text(T("自定义检查间隔")); TextField(T("秒数"), text: $draft.interval).frame(width: 90); Text(T("秒"))
                }
                Text(T("10 秒至 24 小时；保存后自动生效。60 秒 = 1 分钟，300 秒 = 5 分钟。"))
                    .font(.caption).foregroundStyle(.secondary)
                Button(T("打开运行记录")) {
                    runtimeLogText = newestRuntimeLog()
                    showRuntimeLog = true
                }.sheet(isPresented: $showRuntimeLog) {
                    VStack(alignment: .leading, spacing: 12) {
                        Text(MA("运行记录", "Runtime log", "Registro de actividad")).font(.headline)
                        ScrollView {
                            Text(runtimeLogText.isEmpty ? MA("暂无运行记录。", "No runtime records yet.", "Todavía no hay registros.") : runtimeLogText)
                                .font(.system(.callout, design: .monospaced)).textSelection(.enabled)
                                .frame(maxWidth: .infinity, alignment: .leading)
                        }.frame(maxHeight: .infinity)
                        HStack {
                            Button(MA("刷新", "Refresh", "Actualizar")) { runtimeLogText = newestRuntimeLog() }
                            Spacer()
                            Button(T("关闭")) { showRuntimeLog = false }
                        }
                    }.padding(18).frame(width: 700, height: 460)
                }
            }
            WorkspaceCard("历史邮件补总结") {
                Button(T("补总结历史邮件")) { showHistory = true }
                    .disabled(draft.dirty(.mailbox) || draft.saving)
                    .accessibilityIdentifier("mail-history-backfill")
                    .sheet(isPresented: $showHistory) { HistoryBackfillView(store: store) }
                if draft.dirty(.mailbox) {
                    Text(T("请先保存设置，再使用历史邮件补总结。"))
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
        }
    }
    var notesSettingsButton: some View {
        Button(MA("记忆与指令", "Memory & instructions", "Memoria e instrucciones"), systemImage: "book") { showAgentNotes = true }
            .accessibilityIdentifier("agent-notes-settings-open")
            .sheet(isPresented: $showAgentNotes) { AgentNotesEditor(tools: store.assistantTools) }
    }
    private var ai: some View {
        VStack(spacing: 18) {
        WorkspaceCard("选择您喜欢的 AI") {
            Picker(T("分析方式"), selection: $draft.value.ai_provider) {
                Text(T("API（无需安装 Codex）")).tag("api")
                Text(T("Codex（使用已登录的应用）")).tag("codex")
                Text(T("DeepSeek Harness（使用已安装的应用）")).tag("deepseek_harness")
            }.onChange(of: draft.value.ai_provider) { _, _ in draft.value.cli_reasoning_effort = "" }
            if draft.value.ai_provider == "api" {
                TextField(T("基础地址，例如 https://服务商地址/v1"), text: $draft.value.api_base).accessibilityLabel(T("AI 基础地址"))
                TextField(T("模型名（按服务商提供的名称填写）"), text: $draft.value.api_model).accessibilityLabel(T("AI 模型名"))
                SecureField(T("API Key；留空保留此地址已保存的 Key"), text: $draft.apiKey)
                Text(T("支持 OpenAI 兼容的 Chat Completions 接口，自动补全 /chat/completions。API Key 保存在系统钥匙串。"))
                    .font(.caption).foregroundStyle(.secondary)
            }
            if draft.value.ai_provider == "codex" {
                TextField(T("Codex 启动器"), text: $draft.value.codex_path)
                HStack {
                    Button(T("查找 Codex")) { Task { await draft.findCodex() } }
                    Button(T("浏览 Codex……")) {
                        let panel = NSOpenPanel(); panel.canChooseDirectories = true; panel.treatsFilePackagesAsDirectories = false
                        if panel.runModal() == .OK, let url = panel.url { draft.value.codex_path = url.path }
                    }
                }
            }
            if draft.value.ai_provider == "deepseek_harness" {
                HStack {
                    TextField(T("dsh 路径；留空自动查找"), text: $draft.value.harness_path)
                    Button(T("浏览……")) { let panel = NSOpenPanel(); panel.canChooseDirectories = false; if panel.runModal() == .OK, let url = panel.url { draft.value.harness_path = url.path } }
                    Button(T("检测安装")) {
                        let candidates = [draft.value.harness_path, "/Applications/DeepSeek Harness.app/Contents/Resources/runtime/cli/bin/dsh", NSHomeDirectory() + "/Applications/DeepSeek Harness.app/Contents/Resources/runtime/cli/bin/dsh", "/opt/homebrew/bin/dsh", "/usr/local/bin/dsh", NSHomeDirectory() + "/.local/bin/dsh"]
                        if let found = candidates.first(where: { !$0.isEmpty && FileManager.default.isExecutableFile(atPath: $0) }) { draft.value.harness_path = found; draft.message = "已找到 Harness。可保存后测试连接。" }
                        else { draft.message = "未找到 dsh，请先安装 Harness，或浏览选择其 dsh 启动器。" }
                    }
                }
                Text(T("使用本机已安装的 Harness 及其登录、模型配置；请先在 Harness 中完成配置。不会捆绑或下载运行时。"))
                    .font(.caption).foregroundStyle(.secondary)
            }
            if draft.value.ai_provider == "codex" || draft.value.ai_provider == "deepseek_harness" {
                if draft.value.ai_provider == "codex" {
                    CodexModelPicker(path: draft.value.codex_path, offline: store.isTest, model: $draft.value.cli_model, effort: $draft.value.cli_reasoning_effort)
                } else {
                    TextField(MA("模型名（留空使用工具默认设置）", "Model name (leave blank to use tool defaults)", "Modelo (deja en blanco para usar el predeterminado)"), text: $draft.value.cli_model)
                    Picker(MA("思考等级", "Reasoning effort", "Nivel de razonamiento"), selection: $draft.value.cli_reasoning_effort) {
                        Text(MA("工具默认", "Tool default", "Predeterminado")).tag("")
                        Text(MA("高", "High", "Alto")).tag("high")
                        Text(MA("极高", "Extra high", "Muy alto")).tag("max")
                    }
                }
            }
            Text(T("新报告使用所选界面语言，六项分析要求保持一致。无新邮件不调用 AI；手动测试连接会发送一条简短测试消息，可能消耗少量 Token。"))
                .font(.caption).foregroundStyle(.secondary)
            HStack {
                Button(store.testingAPI ? T("正在测试…") : T("测试 AI 连接")) { store.testAPI { _ in } }
                    .disabled(draft.dirty(.ai) || store.testingAPI)
                if store.testingAPI { ProgressView().controlSize(.small) }
            }
            if !store.apiTestResult.isEmpty { Text(T(store.apiTestResult)).textSelection(.enabled).font(.caption) }
            if draft.dirty(.ai) { Text(T("请先保存设置，再测试连接。")).font(.caption).foregroundStyle(.secondary) }
        }
        WorkspaceCard("费用单价") {
            HStack {
                Text(T("币种")); TextField("USD", text: $draft.currency).frame(width: 70)
                Text(T("每百万输入 Token 单价")); TextField("0", text: $draft.inputRate).frame(width: 90)
                Text(T("每百万输出 Token 单价")); TextField("0", text: $draft.outputRate).frame(width: 90)
            }
            Button(T("查看用量记录")) { showUsage = true }
                .accessibilityIdentifier("ai-usage-records")
            Text(T("这些是估算费用使用的单价，不是用量限额。"))
                .font(.caption).foregroundStyle(.secondary)
            Text(T("单价随本页设置统一保存，应用于当前基础地址和模型。"))
                .font(.caption).foregroundStyle(.secondary)
            Text(T("仅记录新发生的调用。接口未返回用量时标为未知；订阅和本地工具的账单无法推算。"))
                .font(.caption).foregroundStyle(.secondary)
        }
        WorkspaceCard("总结提示词") {
            TextEditor(text: $draft.value.summary_prompt)
                .font(.body)
                .frame(minHeight: 130)
                .accessibilityLabel(T("总结提示词"))
            HStack {
                Text(T("留空时使用内置默认提示词；自定义内容会补充到邮件安全要求和六项报告要求之后。保存本页后生效。"))
                    .font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button(T("恢复默认")) { draft.value.summary_prompt = "" }
                    .accessibilityIdentifier("summary-prompt-reset")
            }
        }
        WorkspaceCard(MA("小秘书", "MailAgent", "Agente de correo")) {
            notesSettingsButton
            Toggle(MA("自动联网搜索、读取网页", "Automatically search and read web pages", "Buscar y leer páginas web automáticamente"), isOn: $draft.value.mail_agent_auto_web)
            Text(MA("需审批的操作", "Actions requiring approval", "Acciones que requieren aprobación")).font(.headline)
            ScrollView {
                VStack(spacing: 0) {
                    ForEach(approvalActions.indices, id: \.self) { index in
                        let (key, name) = approvalActions[index]
                        HStack {
                            Text(name)
                            Spacer()
                            Toggle(name, isOn: Binding(get: { draft.value.mail_agent_approvals[key] ?? true }, set: {
                                draft.value.mail_agent_approvals[key] = $0 ? nil : false
                            })).labelsHidden().toggleStyle(.checkbox)
                        }.frame(height: 30)
                    }
                }
            }.frame(height: 150)

        }
        WorkspaceCard("对邮件提问") {
            Toggle(T("按 Enter 发送，按 Shift+Enter 换行"), isOn: $draft.value.chat_enter_to_send)
        }
        }
    }
    private var general: some View {
        Group {
            WorkspaceCard("界面语言") {
                Picker(T("界面语言"), selection: Binding(get: { draft.value.ui_language ?? language.code }, set: { draft.value.ui_language = $0 })) {
                    Text("简体中文").tag("zh"); Text("English").tag("en"); Text("Español").tag("es"); Text("Chinglish（英格力士）").tag("chinglish")
                }
            }
            WorkspaceCard("报告保存位置") {
                HStack { Text(draft.value.output_dir).lineLimit(2).textSelection(.enabled); Spacer(); Button(T("浏览……")) { draft.chooseFolder() } }
                Text(T("新报告保存在所选文件夹／日期／邮件标题-收到时间.md。旧报告保留在原位置。"))
                    .font(.caption).foregroundStyle(.secondary)
            }
            WorkspaceCard("启动与运行") {
                Toggle(T("登录 Mac 时显示菜单栏图标"), isOn: $draft.login)
                Text(T("关闭窗口后继续在菜单栏监听。通过 Dock、菜单或 ⌘Q 退出时，停止后台并保存暂停状态；再次打开后点“开始监听”恢复。"))
                    .font(.caption).foregroundStyle(.secondary)
            }
            WorkspaceCard("通知与免打扰") {
                Toggle(T("系统通知"), isOn: $draft.value.notifications_enabled)
                Toggle(T("启用免打扰时间"), isOn: $draft.value.quiet_hours.enabled)
                HStack {
                    Text(T("开始时间")); TextField("HH:mm", text: $draft.value.quiet_hours.start).frame(width: 80)
                    Text(T("结束时间")); TextField("HH:mm", text: $draft.value.quiet_hours.end).frame(width: 80)
                }
                Text(T("使用电脑本地时间，支持跨午夜；期间继续收信和总结，静音通知不补发。"))
                    .font(.caption).foregroundStyle(.secondary)
                Text(T("相同起止时间表示全天免打扰。")).font(.caption).foregroundStyle(.secondary)
            }
            WorkspaceCard("邮件工具") { AssistantUtilitySettings(store: store) }
            WorkspaceCard("软件更新") { UpdateSettings() }
            WorkspaceCard("帮助") {
                Button(T("使用指南")) { MailHelp.openQuickStart() }
                Button(T("如何获取授权码？")) { try? MailAccountGuide.open() }
            }
            WorkspaceCard("卸载") {
                Button(T("卸载邮件小秘书……"), role: .destructive) { if !store.isTest { ServiceInstaller.uninstall(base: store.base) } }
            }
        }
    }
}

private struct NewMailboxSheet: View {
    let store: MailStore
    @ObservedObject var isolated: SettingsDraft
    let confirm: (SettingsDraft.Account) -> Void
    @Environment(\.dismiss) private var dismiss
    @StagedState private var error = ""
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(T("添加邮箱")).font(.title2)
            ScrollView {
                if !isolated.accounts.isEmpty {
                    StagedAccountFields(account: $isolated.accounts[0]) { gmailTrash in
                        try await isolated.signInMailbox(id: isolated.accounts[0].id, gmailTrash: gmailTrash)
                    }
                }
            }
            if !error.isEmpty { Text(T(error)).foregroundStyle(.red) }
            HStack {
                Button(T("取消")) { dismiss() }
                Spacer()
                Button(T("添加邮箱")) {
                    do {
                        var row = isolated.accounts[0]
                        guard let port = Int(row.port), let proxy = Int(row.proxyPort) else {
                            throw MailCredentials.Failure("请输入有效的端口。")
                        }
                        row.connection.port = port
                        row.connection.proxy_port = proxy
                        row.connection = try row.connection.validated()
                        guard !row.secret.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                            throw MailCredentials.Failure("请填写密码、客户端授权码。")
                        }
                        try MailOAuthLogin.validateCredential(row.secret, connection: row.connection, previous: nil)
                        confirm(row)
                    } catch {
                        self.error = error.localizedDescription
                        ErrorPresentation.shared.show(self.error)
                    }
                }.buttonStyle(.borderedProminent)
            }
        }.padding(20).frame(width: 560, height: 600)
    }
}

private struct StagedAccountFields: View {
    @Binding var account: SettingsDraft.Account
    let signIn: (Bool) async throws -> Void
    @StagedState private var oauthLoggingIn = false
    @StagedState private var oauthMessage = ""
    @StagedState private var oauthSucceeded = false
    private var usesBrowserLogin: Bool { account.connection.offersBrowserLogin }
    private var browserLoginConfigured: Bool {
        MailAccountDraft.browserLoginConfigured(
            provider: account.connection.mail_provider,
            appClientID: MailOAuthApplicationCredentials.clientID(
                for: account.connection.mail_provider == "gmail" ? "google" : "microsoft"),
            savedClientID: account.connection.oauth_client_id)
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Toggle(T("启用此邮箱"), isOn: $account.enabled)
            Picker(T("邮箱服务商"), selection: Binding(get: { account.connection.mail_provider }, set: { id in
                if id != account.connection.mail_provider { account.secret = "" }
                account.connection.mail_provider = id
                if let preset = MailPreset.all.first(where: { $0.id == id }), id != "custom" {
                    account.connection.host = preset.host
                    account.connection.mail_auth = ["gmail", "outlook"].contains(id) ? "oauth2" : "password"
                    account.connection.security = "ssl"; account.port = "993"
                    account.connection.oauth_mode = ["gmail", "outlook"].contains(id) ? "managed" : "manual"
                    account.connection.oauth_client_id = ["gmail", "outlook"].contains(id)
                        ? MailOAuthApplicationCredentials.clientID(for: id == "gmail" ? "google" : "microsoft") : ""
                    account.connection.oauth_tenant = "common"
                } else if id == "custom" {
                    account.connection.host = ""
                    account.connection.mail_auth = "password"
                    account.connection.oauth_mode = "manual"
                    account.connection.oauth_client_id = ""
                    account.connection.oauth_tenant = "common"
                }
                account.providerSelectionIsExplicit = true
            })) { ForEach(MailPreset.all) { Text(T($0.name)).tag($0.id) } }
            TextField(T("邮箱地址，例如 name@example.com"), text: Binding(
                get: { account.connection.account },
                set: {
                    if $0.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(account.connection.account) != .orderedSame {
                        account.secret = ""
                    }
                    account.connection = MailAccountDraft.inferringProvider(account.connection, to: $0, explicit: account.providerSelectionIsExplicit)
                }
            )).accessibilityLabel(T("邮箱地址"))
            TextField(T("IMAP 收件服务器，例如 imap.example.com"), text: $account.connection.host)
            if usesBrowserLogin {
                Picker(T("登录方式"), selection: Binding(
                    get: { account.connection.oauth_mode },
                    set: { mode in
                        guard mode != account.connection.oauth_mode else { return }
                        account.secret = ""
                        account.connection.oauth_mode = mode
                    })) {
                    Text(T("浏览器登录")).tag("managed")
                    Text(T("手动访问令牌")).tag("manual")
                }
                if account.connection.oauth_mode == "managed" {
                    if MailOAuthLogin.isAuthorized(account.secret, connection: account.connection, previous: account.original) {
                        Label(T("已授权"), systemImage: "checkmark.circle")
                        if account.connection.mail_provider == "gmail" {
                            Button(MA("授权移动邮件到垃圾箱", "Authorize moving mail to Trash", "Autorizar mover correos a la papelera")) {
                                beginOAuthLogin(gmailTrash: true)
                            }.disabled(oauthLoggingIn || !browserLoginConfigured)
                        }
                    } else {
                    Button(oauthLoggingIn ? T("正在等待网页登录…") :
                           (account.connection.mail_provider == "gmail" ? T("登录 Google") : T("登录 Microsoft"))) {
                        beginOAuthLogin()
                    }
                    .buttonStyle(.borderedProminent)
                    .tint(.blue)
                    .disabled(oauthLoggingIn || account.connection.account.isEmpty || !browserLoginConfigured)
                    .accessibilityIdentifier("mail-oauth-login")
                    }
                    if !browserLoginConfigured {
                        Text(T("浏览器登录功能暂未配置，请稍后再试。"))
                            .font(.caption).foregroundStyle(.secondary)
                            .accessibilityIdentifier("mail-oauth-not-configured")
                    }
                    Text(account.connection.mail_provider == "gmail"
                         ? T("Gmail 通过 Gmail API 只读获取邮件；发送邮件仅在你明确确认后进行。")
                         : T("Microsoft IMAP 授权可能允许读写邮件；本软件只执行只读操作。"))
                        .font(.caption).foregroundStyle(.secondary)
                    if !oauthMessage.isEmpty {
                        Text(T(oauthMessage)).font(.caption).textSelection(.enabled)
                    }
                } else {
                    SecureField(T("OAuth2 访问令牌"), text: $account.secret)
                }
            } else {
                SecureField(T("应用专用密码/授权码（不是登录密码）"), text: $account.secret)
                Button(T("如何获取授权码？")) { try? MailAccountGuide.open() }
                if let url = MailAccountGuide.credentialPage(for: account.connection.mail_provider) {
                    Link(T("打开邮箱服务商网站"), destination: url)
                }
            }
            Picker(T("邮箱代理"), selection: $account.connection.proxy_mode) {
                Text(T("直连（不使用代理）")).tag("direct"); Text(T("使用系统代理")).tag("system"); Text("HTTP CONNECT").tag("http"); Text("SOCKS5").tag("socks5")
            }
            if ["http", "socks5"].contains(account.connection.proxy_mode) {
                HStack { TextField(T("代理地址，例如 127.0.0.1"), text: $account.connection.proxy_host); TextField(T("代理端口"), text: $account.proxyPort).frame(width: 90) }
            }
            DisclosureGroup {
                VStack(spacing: 12) {
                    HStack {
                        TextField(T("端口"), text: $account.port).frame(width: 90)
                        Picker(T("加密"), selection: $account.connection.security) { Text("SSL/TLS").tag("ssl"); Text("STARTTLS").tag("starttls") }
                    }
                    TextField(T("登录用户名；留空使用邮箱地址"), text: $account.connection.username)
                    TextField(T("邮件文件夹"), text: $account.connection.mail_folder)
                    Toggle(T("读取所有邮件文件夹"), isOn: $account.connection.read_all_mail)
                    Text(T("开启后会监视 IMAP 中所有可读取的文件夹，并分别保存进度；关闭时只读取上方设置的文件夹。"))
                        .font(.caption).foregroundStyle(.secondary)
                }.padding(.top, 8)
            } label: {
                Text(T("高级连接选项")).background {
                    if CommandLine.arguments.contains("--self-test") { NativeTestAnchor(identifier: "mail-advanced-disclosure") }
                }
            }
        }
        .alert(account.connection.mail_provider == "gmail" ? T("登录 Google") : T("登录 Microsoft"),
               isPresented: $oauthSucceeded) {
            Button(T("好"), role: .cancel) {}
        } message: {
            Text(T("登录已完成；凭据将在点击保存后安全写入钥匙串。"))
        }
    }
    private func beginOAuthLogin(gmailTrash: Bool = false) {
        oauthMessage = ""
        oauthLoggingIn = true
        Task {
            do {
                try await signIn(gmailTrash)
                account.connection.mail_auth = "oauth2"
                account.connection.oauth_mode = "managed"
                oauthLoggingIn = false
                oauthSucceeded = true
            } catch {
                oauthMessage = error.localizedDescription
                oauthLoggingIn = false
                ErrorPresentation.shared.show(oauthMessage)
            }
        }
    }
}
