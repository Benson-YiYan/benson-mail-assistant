import SwiftUI
import AppKit

typealias AgentState<Value> = SwiftUI.State<Value>
func MA(_ zh: String, _ en: String, _ es: String) -> String {
    switch AppLanguage.shared.code {
    case "en": en
    case "es": es
    case "chinglish": AppLanguage.shared.translate(zh)
    default: zh
    }
}

struct MailAgentView: View {
    @ObservedObject private var language = AppLanguage.shared
    @StateObject private var tools: AssistantTools
    @StateObject private var reviewTools: AssistantTools
    @StateObject private var navigationTools: AssistantTools
    @StateObject private var generationTools: AssistantTools
    @StateObject private var notesTools: AssistantTools
    @AgentState private var conversations: [[String: Any]] = []
    @AgentState private var messageCount = 0
    @AgentState private var messages: [[String: Any]] = []
    @AgentState private var reports: [[String: Any]] = []
    @AgentState private var mailboxes: [String] = []
    @AgentState private var conversation = ""
    @AgentState private var selectedMailboxes: Set<String> = []
    @AgentState private var selectedReports: Set<String> = []
    @AgentState private var showMailboxes = false
    @AgentState private var showReports = false
    private var report: String { selectedReports.count == 1 ? selectedReports.first ?? "" : "" }
    @AgentState private var question = ""
    @AgentState private var files: [URL] = []
    @AgentState private var drafts: [String: (String, [URL])] = [:]
    @AgentState private var chatNotices: [String: String] = [:]
    @AgentState private var compressed = false
    @AgentState private var workspace = false
    @AgentState private var showRules = false
    let active: Bool
    let reviewRequest: UUID
    @AgentState private var showReviews = false
    let enterToSend: Bool
    let reportsChanged: () -> Void
    @AgentState private var replyReviewCount = 0
    @AgentState private var pendingActionCount = 0
    @AgentState private var webMode = "auto"
    @AgentState private var workspaceMode = "auto"
    @AgentState private var generationMode = "auto"
    @AgentState private var memoryMode = "auto"
    @AgentState private var showNotes = false
    @AgentState private var streamingID: String?
    @AgentState private var streamingFiles: [String] = []
    @AgentState private var streamingHistory: [[String: Any]] = []
    @AgentState private var streamingCompressed = false
    @AgentState private var streamingMessageCount = 0
    private var streamingHere: Bool { streamingID == conversation }
    @AgentState private var streamingQuestion = ""
    @AgentState private var partialAnswer = ""
    @AgentState private var notice = ""
    @AgentState private var pendingProposal: AgentPendingAction?
    private var conversationTitle: String {
        conversations.first { $0["id"] as? String == conversation }?["title"] as? String
            ?? MA("新对话", "New chat", "Nueva conversación")
    }

    init(base: URL, offline: Bool, active: Bool, enterToSend: Bool, reviewRequest: UUID, reportsChanged: @escaping () -> Void = {}) {
        self.reportsChanged = reportsChanged
        self.active = active
        self.reviewRequest = reviewRequest
        self.enterToSend = enterToSend
        _tools = StateObject(wrappedValue: AssistantTools(base: base, offline: offline))
        _reviewTools = StateObject(wrappedValue: AssistantTools(base: base, offline: offline))
        _navigationTools = StateObject(wrappedValue: AssistantTools(base: base, offline: offline))
        _generationTools = StateObject(wrappedValue: AssistantTools(base: base, offline: offline))
        _notesTools = StateObject(wrappedValue: AssistantTools(base: base, offline: offline))
    }

    var body: some View {
        VStack(spacing: 0) {
            HSplitView {
                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 6) {
                        Text(MA("对话", "Chats", "Conversaciones"))
                            .font(.headline)
                            .lineLimit(1)
                        Spacer(minLength: 0)
                        Button(MA("加载对话", "Load chats", "Cargar conversaciones"), systemImage: "arrow.clockwise", action: refresh)
                            .help(MA("加载对话", "Load chats", "Cargar conversaciones"))
                            .disabled(navigationTools.busy)
                        Button(MA("新建对话", "New chat", "Nueva conversación"), systemImage: "plus", action: create)
                            .help(MA("新建对话", "New chat", "Nueva conversación"))
                            .disabled(navigationTools.busy)
                    }
                    .controlSize(.small)
                    .padding(.horizontal, 12)
                    .frame(height: 46)
                    Divider()
                    List {
                        ForEach(conversations.indices, id: \.self) { index in
                            let row = conversations[index]
                            let id = row["id"] as? String ?? ""
                            let title = row["title"] as? String ?? MA("新对话", "New chat", "Nueva conversación")
                            Button { if id != conversation { load(id) } } label: {
                                Text(title)
                                .lineLimit(2)
                                .frame(maxWidth: .infinity, alignment: .leading)
                                .foregroundStyle(id == conversation ? Color.white : Color.primary)
                                .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .disabled(navigationTools.busy)
                            .listRowInsets(EdgeInsets(top: 2, leading: 8, bottom: 2, trailing: 8))
                            .listRowBackground(id == conversation ? Color.accentColor : Color.clear)
                            .accessibilityAddTraits(id == conversation ? .isSelected : [])
                            .contextMenu {
                                Button(MA("复制对话为 Markdown", "Copy conversation as Markdown", "Copiar conversación como Markdown")) {
                                    Task {
                                        guard let value = await run("copy_markdown", ["id": id]), let markdown = value["markdown"] as? String else { return }
                                        NSPasteboard.general.clearContents()
                                        NSPasteboard.general.setString(markdown, forType: .string)
                                    }
                                }.disabled(id == streamingID)

                                Button(MA("重命名", "Rename", "Cambiar nombre")) {
                                    if let newName = agentName(title) {
                                        Task { if await run("rename", ["id": id, "title": newName]) != nil { await listChats() } }
                                    }
                                }.disabled(id == streamingID)
                                Button(MA("删除对话", "Delete chat", "Eliminar conversación"), role: .destructive) {
                                    guard agentConfirm(MA("删除此对话？", "Delete this chat?", "¿Eliminar esta conversación?")) else { return }
                                    Task {
                                        if await run("delete", ["id": id]) != nil {
                                            if conversation == id { select(""); messages = []; compressed = false; pendingProposal = nil }
                                            drafts.removeValue(forKey: id); chatNotices.removeValue(forKey: id)
                                            await listChats()
                                        }
                                    }
                                }.disabled(id == streamingID)
                            }
                        }
                    }
                    .listStyle(.sidebar)
                }
                .frame(minWidth: 210, idealWidth: 235, maxWidth: 270)
                VStack(alignment: .leading, spacing: 0) {
                    HStack(spacing: 10) {
                        Text(conversationTitle)
                            .font(.headline)
                            .lineLimit(1)
                            .truncationMode(.middle)
                            .help(conversationTitle)
                        Spacer(minLength: 8)
                        Button(MA("记忆与指令", "Memory & instructions", "Memoria e instrucciones"), systemImage: "book") { showNotes = true }.accessibilityIdentifier("agent-notes-open")
                        Button(MA("回复审核", "Review replies", "Revisar respuestas"), systemImage: "tray") { showReviews = true }
                            .overlay(alignment: .topTrailing) { countBadge(replyReviewCount) }
                            .help(MA("回复审核", "Review replies", "Revisar respuestas"))
                        Button(MA("来信规则", "Incoming mail rules", "Reglas de correo entrante"), systemImage: "line.3.horizontal.decrease.circle") { showRules = true }
                            .disabled(tools.busy)
                            .help(MA("来信规则", "Incoming mail rules", "Reglas de correo entrante"))
                        Button(MA("工作区", "Workspace", "Espacio de trabajo"), systemImage: "folder") { workspace = true }
                            .disabled(tools.busy)
                            .help(MA("工作区", "Workspace", "Espacio de trabajo"))
                    }
                    .controlSize(.small)
                    .frame(height: 46)
                    Divider()
                    history.frame(maxWidth: .infinity, maxHeight: .infinity)
                    if compressed {
                        Text(MA("早期上下文已压缩", "Earlier context was compressed", "Se comprimió el contexto anterior")).font(.caption).foregroundStyle(.secondary)
                    }
                    if let pendingProposal {
                        Button(MA("查看待确认操作", "Review pending action", "Revisar acción pendiente")) { pendingAction = pendingProposal }
                            .overlay(alignment: .topTrailing) { countBadge(pendingActionCount) }
                    }
                    if !notice.isEmpty { Text(notice).foregroundStyle(.secondary).textSelection(.enabled) }
                    if let error = [tools.error, navigationTools.error].first(where: { !$0.isEmpty }) { Text(T(error)).foregroundStyle(.red).textSelection(.enabled) }
                    composer
                }
                .padding(.horizontal, 14)
                .padding(.bottom, 12)
                .frame(minWidth: 420, maxWidth: .infinity)
            }
        }
        .task(id: active) {
            if active { await listChats() }
        }
        .onChange(of: reviewRequest) { _, _ in showReviews = true }
        .sheet(isPresented: $showReviews, onDismiss: { Task { await listChats(); if !conversation.isEmpty { load(conversation) } } }) { MailAgentReviewView(tools: reviewTools) }
        .sheet(isPresented: $showNotes) { AgentNotesEditor(tools: notesTools) }
        .sheet(isPresented: $workspace) { MailAgentWorkspace(tools: tools, report: report) }
        .sheet(isPresented: $showRules) { MailAgentRulesView(tools: tools) }
        .sheet(item: $pendingAction) { confirmation($0) }
    }

    private var history: some View {
        ConversationTranscriptView(messages: messages.map { row in
            ReportChatMessage(role: row["role"] as? String ?? "assistant",
                              content: row["content"] as? String ?? row["text"] as? String ?? "",
                              files: (row["files"] as? [[String: Any]] ?? []).compactMap { $0["name"] as? String })
        }, question: streamingHere ? streamingQuestion : "", partial: streamingHere ? partialAnswer : "", pending: streamingHere,
        files: streamingHere ? streamingFiles : [], assistantName: MA("小秘书", "MailAgent", "Agente de correo"),
        welcomeText: MA("开始一段新对话。", "Start a new conversation.", "Inicia una conversación nueva."),
        totalMessages: messageCount, canLoadEarlier: !streamingHere && !navigationTools.busy && !tools.busy,
        onLoadEarlier: { limit in await loadHistory(conversation, limit: limit, earlier: true) })
        .id(conversation)
    }

    private var composer: some View {
        VStack(alignment: .leading, spacing: 6) {
            let labels = [(webMode, MA("联网搜索", "web search", "búsqueda web")),
                          (workspaceMode, MA("引用工作区", "workspace", "espacio de trabajo")),
                          (generationMode, MA("生成文件", "file generation", "generación de archivos")),
                          (memoryMode, MA("更新记忆", "update memory", "actualizar memoria"))]
            let selected = labels.filter { $0.0 != "auto" }.map { mode, label in
                (mode == "require" ? MA("必须", "Require: ", "Obligatorio: ") : MA("禁止", "Forbid: ", "Prohibido: ")) + label
            } + (selectedMailboxes.isEmpty ? [] : [MA("邮箱", "Mailboxes", "Buzones") + " \(selectedMailboxes.count)"])
              + (selectedReports.isEmpty ? [] : [MA("邮件", "Emails", "Correos") + " \(selectedReports.count)"])
            if !selected.isEmpty {
                Text(MA("已指定小秘书：", "Selected for MailAgent: ", "Seleccionado: ") + selected.joined(separator: "、"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
            }
            if !files.isEmpty {
                ScrollView(.horizontal) {
                    HStack(spacing: 6) {
                        ForEach(files, id: \.self) { url in
                            Button(url.lastPathComponent, systemImage: "xmark.circle") { files.removeAll { $0 == url } }
                                .help(MA("移除附件", "Remove attachment", "Quitar adjunto"))
                        }
                    }
                }
                .controlSize(.small)
            }
            VStack(spacing: 2) {
                ChatComposer(text: $question, enabled: !streamingHere, enterToSend: enterToSend, send: send)
                    .frame(height: 52)
                    .accessibilityLabel(MA("输入邮件相关问题", "Ask about your mail", "Pregunta sobre tu correo"))
                HStack {
                    Menu {
                        Button(MA("选择邮箱", "Select mailboxes", "Seleccionar buzones")) { showMailboxes = true }
                        Button(MA("选择邮件", "Select messages", "Seleccionar correos")) { showReports = true }
                        Button(MA("添加文件", "Add files", "Añadir archivos")) {
                            for file in agentPick(multiple: true) where !files.contains(file) { files.append(file) }
                        }
                        modeMenu(MA("联网搜索", "Web search", "Búsqueda web"), $webMode)
                        modeMenu(MA("引用工作区", "Reference workspace", "Incluir espacio de trabajo"), $workspaceMode)
                        modeMenu(MA("生成文件", "Generate files", "Generar archivos"), $generationMode)
                        modeMenu(MA("更新记忆", "Update memory", "Actualizar memoria"), $memoryMode)
                    } label: { Image(systemName: "plus") }
                    .accessibilityIdentifier("agent-options-menu")
                    .accessibilityLabel(MA("对话选项", "Conversation options", "Opciones de conversación"))
                    .help(MA("对话选项", "Conversation options", "Opciones de conversación"))
                    Spacer()
                    if streamingID != nil { ProgressView().controlSize(.small) }
                    Button(MA("发送", "Send", "Enviar"), systemImage: "arrow.up", action: send)
                        .help(MA("发送", "Send", "Enviar"))
                        .buttonStyle(.borderedProminent)
                        .disabled(streamingID != nil || navigationTools.busy || (question.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && files.isEmpty))
                }
                .controlSize(.small)
                .padding(.horizontal, 5)
                .padding(.bottom, 3)
            }
            .padding(6)
            .background(Color(nsColor: .textBackgroundColor), in: RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(nsColor: .separatorColor), lineWidth: 1))
        }
        .sheet(isPresented: $showMailboxes) {
            AgentReferencePicker(title: MA("选择邮箱", "Select mailboxes", "Seleccionar buzones"),
                rows: mailboxes.map { ($0, $0) }, initial: selectedMailboxes, limit: 50) { selection in
                selectedMailboxes = selection
                selectedReports.formIntersection(availableReports.compactMap { $0["path"] as? String })
            }
        }
        .sheet(isPresented: $showReports) {
            AgentReferencePicker(title: MA("选择邮件", "Select messages", "Seleccionar correos"),
                rows: availableReports.compactMap { row in
                    guard let path = row["path"] as? String else { return nil }
                    return (path, [row["title"], row["mailbox"]].compactMap { $0 as? String }.joined(separator: " · "))
                }, initial: selectedReports, limit: 20) { selectedReports = $0 }
        }
    }

    func modeMenu(_ label: String, _ mode: Binding<String>) -> some View {
        Picker(label, selection: mode) {
            Text(MA("未指定", "Automatic", "Automático")).tag("auto")
            Text(MA("必须", "Require", "Obligatorio")).tag("require")
            Text(MA("禁止", "Forbid", "Prohibido")).tag("forbid")
        }
    }

    private var availableReports: [[String: Any]] {
        reports.filter { row in
            selectedMailboxes.isEmpty || selectedMailboxes.contains { mailbox in
                (row["mailbox"] as? String)?.caseInsensitiveCompare(mailbox) == .orderedSame
            }
        }
    }

    private func run(_ op: String, _ values: [String: Any] = [:]) async -> [String: Any]? {
        await tools.perform("mail_agent", values.merging(["op": op]) { _, op in op })
    }

    private func navigate(_ op: String, _ values: [String: Any] = [:]) async -> [String: Any]? {
        await navigationTools.perform("mail_agent", values.merging(["op": op]) { _, op in op })
    }

    private func listChats() async {
        guard let result = await navigate("list") else { return }
        replyReviewCount = result["reply_review_count"] as? Int ?? 0
        conversations = result["conversations"] as? [[String: Any]] ?? []
        mailboxes = result["mailboxes"] as? [String] ?? []
        reports = result["reports"] as? [[String: Any]] ?? []
        selectedMailboxes.formIntersection(mailboxes)
        selectedReports.formIntersection(availableReports.compactMap { $0["path"] as? String })
    }

    private func select(_ id: String) {
        guard conversation != id else { return }
        if !conversation.isEmpty { drafts[conversation] = (question, files) }
        messageCount = 0
        conversation = id
        (question, files) = drafts[id] ?? ("", [])
        notice = chatNotices[id] ?? ""
    }

    private func refresh() { Task { await listChats() } }
    private func create() { Task { _ = await newConversation() } }
    private func newConversation() async -> Bool {
        guard let result = await navigate("create", ["title": MA("新对话", "New chat", "Nueva conversación"), "preserve_conversations": streamingID.map { [$0] } ?? []]), let id = result["id"] as? String else { return false }
        let first = conversation.isEmpty ? (question, files) : ("", [])
        select(id)
        (question, files) = first
        messages = []
        compressed = false
        pendingProposal = nil
        await listChats()
        return true
    }

    private func load(_ id: String) {
        let limit = id == conversation ? max(60, messages.count) : 60
        Task { await loadHistory(id, limit: limit) }
    }

    private func loadHistory(_ id: String, limit: Int, earlier: Bool = false) async -> Bool {
        guard !id.isEmpty, !navigationTools.busy, !earlier || !tools.busy else { return false }
        if id == streamingID {
            guard !earlier else { return false }
            select(id)
            messages = streamingHistory
            messageCount = streamingMessageCount
            compressed = streamingCompressed
            pendingProposal = nil
            return true
        }
        guard let result = await navigate("history", ["id": id, "limit": limit]) else { return false }
        guard !earlier || conversation == id else { return false }
        select(id)
        show(result)
        return true
    }

    private func show(_ result: [String: Any]) {
        if result["reports_changed"] as? Bool == true {
            let removed = (result["batch_results"] as? [[String: Any]] ?? []).compactMap { target in
                target["status"] as? String == "completed" ? target["path"] as? String : nil
            }
            selectedReports.subtract(removed)
            reports.removeAll { removed.contains($0["path"] as? String ?? "") }
            reportsChanged()
        }
        if let history = result["messages"] as? [[String: Any]] {
            messages = history
            messageCount = result["message_count"] as? Int ?? history.count
        }
        compressed = result["compressed"] as? Bool ?? false
        readAction(result)
    }

    private func send() {
        let text = question.trimmingCharacters(in: .whitespacesAndNewlines)
        guard streamingID == nil, !navigationTools.busy, !tools.busy, !text.isEmpty || !files.isEmpty else { return }
        Task {
            if conversation.isEmpty {
                guard await newConversation() else { return }
            }
            let id = conversation, attachments = files
            let values: [String: Any] = ["id": id, "text": text, "limit": max(60, messages.count), "mailboxes": selectedMailboxes.sorted(),
                                         "reports": selectedReports.sorted(), "files": attachments.map(\.path), "workspace_mode": workspaceMode, "web_mode": webMode, "generation_mode": generationMode, "memory_mode": memoryMode]
            streamingHistory = messages; streamingCompressed = compressed; streamingMessageCount = messageCount
            streamingID = id; streamingQuestion = text; partialAnswer = ""; streamingFiles = attachments.map(\.path)
            question = ""; files = []
            let result = await generationTools.perform("mail_agent", values.merging(["op": "send"]) { _, op in op },
                onProgress: { partialAnswer = $0 })
            streamingID = nil; streamingQuestion = ""; partialAnswer = ""; streamingFiles = []; streamingHistory = []
            chatNotices[id] = result == nil ? generationTools.error : nil
            if result == nil, conversation != id, let saved = drafts[id], saved.0.isEmpty && saved.1.isEmpty {
                drafts[id] = (text, attachments)
            }
            if conversation == id {
                if let result { notice = ""; show(result) }
                else {
                    notice = generationTools.error
                    if question.isEmpty && files.isEmpty { question = text; files = attachments }
                }
            }
            await listChats()
        }
    }

    @AgentState private var pendingAction: AgentPendingAction?
    private func readAction(_ result: [String: Any]) {
        pendingProposal = (result["proposal"] as? [String: Any]).map { AgentPendingAction(values: $0) }
        pendingActionCount = result["pending_action_count"] as? Int ?? 0
    }

    @ViewBuilder private func countBadge(_ count: Int) -> some View {
        if count > 0 {
            Text("\(count)").font(.caption2.bold()).foregroundStyle(.white).padding(.horizontal, 5).padding(.vertical, 2)
                .background(.red, in: Capsule()).offset(x: 6, y: -6).allowsHitTesting(false)
        }
    }

    private func confirmation(_ action: AgentPendingAction) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(action.title).font(.headline)
            ScrollView {
                VStack(alignment: .leading, spacing: 8) {
                    ForEach(action.details, id: \.self) { Text($0).textSelection(.enabled) }
                }.frame(maxWidth: .infinity, alignment: .leading)
            }.frame(height: 220)
            HStack {
                Spacer()
                Button(T("取消")) { pendingAction = nil }
                Button(MA("确认", "Confirm", "Confirmar")) {
                    pendingAction = nil
                    Task {
                        let id = conversation
                        if let result = await run("confirm", ["id": id, "proposal_id": action.token, "confirmed": true, "limit": max(60, messages.count)]), conversation == id {
                            show(result)
                            notice = ""
                        }
                    }
                }.buttonStyle(.borderedProminent).disabled(action.token.isEmpty || navigationTools.busy || streamingHere)
            }
        }.padding(20).frame(width: 580)
    }
}

private struct AgentPendingAction: Identifiable {
    let id = UUID()
    let values: [String: Any]
    var token: String { values["id"] as? String ?? "" }
    var title: String {
        switch values["kind"] as? String {
        case "send": MA("确认发送邮件", "Confirm sending email", "Confirma el envío del correo")
        case "trash": MA("确认将邮件移到垃圾箱", "Confirm moving email to trash", "Confirma mover el correo a la papelera")
        case "report_trash": MA("确认将本地报告移到废纸篓", "Confirm moving local reports to Trash", "Confirma mover los informes locales a la papelera")
        case "incoming_rule": MA("确认修改来信规则", "Confirm incoming rule change", "Confirmar cambio de regla")
        case "app_setting": MA("确认修改设置", "Confirm setting change", "Confirmar cambio de configuración")
        case "report_grouping": MA("确认调整报告树", "Confirm report grouping", "Confirma la agrupación de informes")
        case "workspace_create": MA("确认新建文件夹", "Confirm creating a folder", "Confirma la creación de la carpeta")
        case "workspace_rename": MA("确认移动或重命名项目", "Confirm moving or renaming the item", "Confirma el cambio de ubicación o nombre")
        case "workspace_save": MA("确认保存到工作区", "Confirm saving to workspace", "Confirma guardar en el espacio de trabajo")
        case "workspace_generate": MA("确认生成文件", "Confirm generating a file", "Confirma generar archivo")
        case "workspace_edit": MA("确认编辑文件", "Confirm editing the file", "Confirma editar archivo")
        case "workspace_delete": MA("确认删除工作区项目", "Confirm deleting the workspace item", "Confirma la eliminación del elemento")
        default: MA("确认智能体操作", "Confirm MailAgent action", "Confirma la acción del agente")
        }
    }
    var details: [String] {
        let fields = [
            ("mailbox", MA("邮箱", "Mailbox", "Buzón")),
            ("recipient", MA("收件人", "Recipient", "Destinatario")),
            ("sender", MA("发件人", "Sender", "Remitente")),
            ("subject", MA("标题", "Subject", "Asunto")),
            ("path", MA("路径", "Path", "Ruta")),
            ("source_names", MA("待保存文件", "Files to save", "Archivos que se guardarán")),
            ("destination", MA("目标位置", "Destination", "Destino")),
            ("changes", MA("修改前后", "Before and after", "Antes y después")),
            ("body", MA("正文", "Body", "Cuerpo"))
        ]
        var details = fields.compactMap { key, label -> String? in
            guard let value = values[key] as? String else { return nil }
            return label + "\n" + value
        }
        if let levels = values["levels"] as? [String] {
            let groups = levels.compactMap(ReportTree.Dimension.init(rawValue:)).map(\.label)
            details.append(MA("分组顺序", "Grouping order", "Orden de agrupación") + "\n" + groups.joined(separator: " → "))
        }
        if let targets = values["targets"] as? [[String: Any]] {
            details += targets.enumerated().map { index, target in
                let fields = ["subject", "sender", "mailbox", "folder", "path"].compactMap { target[$0] as? String }.filter { !$0.isEmpty }
                return "\(index + 1). " + fields.joined(separator: "\n")
            }
        }
        return details
    }
}

@MainActor func agentPick(directory: Bool = false, multiple: Bool = false) -> [URL] {
    let panel = NSOpenPanel()
    panel.canChooseFiles = !directory
    panel.canChooseDirectories = directory
    panel.canCreateDirectories = directory
    panel.allowsMultipleSelection = multiple
    return panel.runModal() == .OK ? panel.urls : []
}

@MainActor func agentName(_ existing: String = "") -> String? {
    let dialog = NSAlert()
    dialog.messageText = MA("输入名称", "Enter a name", "Introduce un nombre")
    let input = NSTextField(string: existing)
    input.frame.size = NSSize(width: 290, height: 26)
    dialog.accessoryView = input
    dialog.addButton(withTitle: T("保存"))
    dialog.addButton(withTitle: T("取消"))
    dialog.window.initialFirstResponder = input
    guard dialog.runModal() == .alertFirstButtonReturn else { return nil }
    let name = input.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
    return name.isEmpty ? nil : name
}

@MainActor func agentConfirm(_ title: String) -> Bool {
    let alert = NSAlert()
    alert.messageText = title
    alert.addButton(withTitle: T("取消"))
    alert.addButton(withTitle: MA("确认", "Confirm", "Confirmar"))
    return alert.runModal() == .alertSecondButtonReturn
}

private struct AgentReferencePicker: View {
    let title: String
    let rows: [(String, String)]
    let limit: Int
    let apply: (Set<String>) -> Void
    @Environment(\.dismiss) private var dismiss
    @AgentState private var selection: Set<String>
    @AgentState private var filter = ""

    init(title: String, rows: [(String, String)], initial: Set<String>, limit: Int, apply: @escaping (Set<String>) -> Void) {
        self.title = title; self.rows = rows; self.limit = limit; self.apply = apply
        _selection = AgentState(initialValue: initial)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(title).font(.headline)
            TextField(MA("搜索列表", "Filter list", "Filtrar lista"), text: $filter)
            List {
                ForEach(rows.indices, id: \.self) { index in
                    let (key, label) = rows[index]
                    if filter.isEmpty || label.localizedCaseInsensitiveContains(filter) {
                        Toggle(label, isOn: Binding(get: { selection.contains(key) }, set: { on in
                            if on { selection.insert(key) } else { selection.remove(key) }
                        })).toggleStyle(.checkbox).disabled(selection.count >= limit && !selection.contains(key))
                    }
                }
            }
            HStack {
                Button(MA("清空", "Clear", "Borrar")) { selection.removeAll() }
                Text("\(selection.count) / \(limit)").foregroundStyle(.secondary)
                Spacer()
                Button(T("取消")) { dismiss() }
                Button(MA("确认", "Confirm", "Confirmar")) { apply(selection); dismiss() }.buttonStyle(.borderedProminent)
            }
        }.padding(18).frame(width: 580, height: 420)
    }
}
