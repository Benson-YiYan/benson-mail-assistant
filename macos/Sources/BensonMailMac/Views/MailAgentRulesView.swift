import SwiftUI

private struct AgentRule: Identifiable {
    var id = UUID()
    var enabled = true
    var field = "subject"
    var comparison = "contains"
    var value = ""
    var action = "move"
    var destination = ""
    var tone = ""
    var instructions = ""
    var replyMode = "ai"
    var replyBody = ""
    var replyEmlPath = ""
    var remind = true
    var allMail = false

    init(_ values: [String: Any] = [:]) {
        enabled = values["enabled"] as? Bool ?? enabled
        field = values["field"] as? String ?? field
        comparison = values["comparison"] as? String ?? comparison
        value = values["value"] as? String ?? value
        action = values["action"] as? String ?? action
        destination = values["destination"] as? String ?? destination
        tone = values["tone"] as? String ?? tone
        instructions = values["instructions"] as? String ?? instructions
        replyMode = values["reply_mode"] as? String ?? replyMode
        replyBody = values["reply_body"] as? String ?? replyBody
        replyEmlPath = values["reply_eml_path"] as? String ?? replyEmlPath
        remind = values["remind"] as? Bool ?? remind
        allMail = action == "reply" && value.isEmpty
    }

    var data: [String: Any] {
        ["enabled": enabled, "field": field, "comparison": comparison, "value": action == "reply" && allMail ? "" : value,
         "action": action, "destination": destination, "tone": tone, "instructions": instructions, "remind": remind,
         "reply_mode": action == "reply" ? replyMode : "ai", "reply_body": customReply ? replyBody : "",
         "reply_eml_path": emlReply ? replyEmlPath : ""]
    }
    var customReply: Bool { action == "reply" && replyMode == "custom" }
    var emlReply: Bool { action == "reply" && replyMode == "eml" }
    var valid: Bool {
        (action == "reply" && allMail || !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            && (!customReply || (!replyBody.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && replyBody.unicodeScalars.count <= 16000))
            && (!emlReply || !replyEmlPath.isEmpty)
            && (!["move", "save", "attachments"].contains(action) || !destination.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
    }
}

struct MailAgentRulesView: View {
    @ObservedObject var tools: AssistantTools
    @Environment(\.dismiss) private var dismiss
    @AgentState private var rules: [AgentRule] = []
    @AgentState private var results: [String] = []
    @AgentState private var saved = false
    @AgentState private var loaded = false
    @AgentState private var baseline: [RuleFingerprint] = []

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(MA("来信规则", "Incoming mail rules", "Reglas de correo entrante")).font(.title2.bold())
                Spacer()
                Button(MA("添加规则", "Add rule", "Añadir regla"), systemImage: "plus") { rules.append(AgentRule()); changed() }
            }
            List {
                ForEach($rules) { $rule in
                    ruleEditor($rule)
                }
            }
            if !results.isEmpty {
                ScrollView {
                    VStack(alignment: .leading, spacing: 4) {
                        ForEach(results.indices, id: \.self) { index in Text(results[index]).textSelection(.enabled) }
                    }.frame(maxWidth: .infinity, alignment: .leading)
                }.frame(maxHeight: 120)
            }
            if saved { Text(MA("已保存来信规则", "Incoming mail rules saved", "Reglas guardadas")).foregroundStyle(.secondary) }
            if !tools.error.isEmpty { Text(T(tools.error)).foregroundStyle(.red).textSelection(.enabled) }
            HStack {
                if tools.busy { ProgressView().controlSize(.small) }
                Button(MA("试跑", "Preview matches", "Simular reglas")) { Task { await preview() } }.disabled(!valid)
                Spacer()
                Button(T("关闭")) {
                    if !dirty || agentConfirm(MA("放弃未保存的来信规则？", "Discard unsaved rules?", "¿Descartar las reglas sin guardar?")) { dismiss() }
                }
                Button(T("保存")) { Task { await save() } }.buttonStyle(.borderedProminent).disabled(!valid || !dirty)
            }
        }.padding(18).frame(width: 720, height: 550).disabled(tools.busy)
        .interactiveDismissDisabled(dirty)
        .task { await load() }
    }

    private func ruleEditor(_ rule: Binding<AgentRule>) -> some View {
        let id = rule.wrappedValue.id
        return VStack(alignment: .leading, spacing: 8) {
            HStack {
                Toggle(MA("启用", "Enabled", "Activada"), isOn: rule.enabled)
                Spacer()
                Button(MA("上移", "Move up", "Subir"), systemImage: "arrow.up") { move(id, -1) }.labelStyle(.iconOnly)
                Button(MA("下移", "Move down", "Bajar"), systemImage: "arrow.down") { move(id, 1) }.labelStyle(.iconOnly)
                Button(T("删除"), systemImage: "trash", role: .destructive) { rules.removeAll { $0.id == id }; changed() }.labelStyle(.iconOnly)
            }
            Picker(MA("执行", "Action", "Acción"), selection: rule.action) {
                Text(MA("移动到邮箱文件夹", "Move to mail folder", "Mover a carpeta de correo")).tag("move")
                Text(MA("保存邮件到电脑", "Save message to this computer", "Guardar correo en este equipo")).tag("save")
                Text(MA("移到垃圾箱", "Move to trash", "Mover a la papelera")).tag("trash")
                Text(MA("自动下载附件", "Download attachments", "Descargar adjuntos")).tag("attachments")
                Text(MA("自动回复", "Reply automatically", "Responder automáticamente")).tag("reply")
            }
            if rule.wrappedValue.action == "reply" {
                Toggle(MA("自动回复所有邮件", "Reply to all incoming messages", "Responder a todos los mensajes entrantes"), isOn: rule.allMail)
            }
            if rule.wrappedValue.action != "reply" || !rule.wrappedValue.allMail {
                HStack {
                    Picker(MA("当", "When", "Cuando"), selection: rule.field) {
                        Text(MA("正文", "Body", "Cuerpo")).tag("body")
                        Text(MA("标题", "Subject", "Asunto")).tag("subject")
                        Text(MA("发件邮箱", "Sender email", "Correo del remitente")).tag("sender")
                        Text(MA("收件邮箱", "Receiving mailbox", "Buzón receptor")).tag("mailbox")
                    }
                    Picker("", selection: rule.comparison) {
                        Text(MA("是", "Is", "Es")).tag("equals")
                        Text(MA("包括", "Contains", "Contiene")).tag("contains")
                        Text(MA("不包括", "Does not contain", "No contiene")).tag("not_contains")
                    }.labelsHidden()
                    TextField(MA("匹配内容", "Match text", "Texto a buscar"), text: rule.value)
                }
            }
            if rule.wrappedValue.action == "reply" {
                Picker(MA("回复方式", "Reply mode", "Modo de respuesta"), selection: rule.replyMode) {
                    Text(MA("AI 生成", "Generate with AI", "Generar con IA")).tag("ai")
                    Text(MA("自定义回复", "Custom reply", "Respuesta personalizada")).tag("custom")
                    Text(MA("导入 EML", "Import EML", "Importar EML")).tag("eml")
                }
                if rule.wrappedValue.emlReply {
                    HStack {
                        Button(MA("选择 EML 邮件", "Choose EML message", "Elegir mensaje EML")) {
                            if let source = pickEmailMessage() { rule.replyEmlPath.wrappedValue = source.path }
                        }
                        Text(rule.wrappedValue.replyEmlPath.isEmpty
                             ? MA("尚未选择邮件", "No message selected", "No se ha seleccionado un mensaje")
                             : URL(fileURLWithPath: rule.wrappedValue.replyEmlPath).lastPathComponent)
                            .font(.caption).lineLimit(2).textSelection(.enabled)
                    }
                    Text(MA("保存规则时导入邮件内容和附件，不调用 AI。收件人仍为来信的回复地址。", "Saving imports the message content and attachments without AI. Replies still go to the incoming message’s reply address.", "Al guardar se importan el contenido y los adjuntos sin IA. La respuesta se envía a la dirección de respuesta del correo entrante."))
                        .font(.caption).foregroundStyle(.secondary)
                } else if rule.wrappedValue.customReply {
                    TextField(MA("回复正文", "Reply body", "Cuerpo de la respuesta"),
                              text: rule.replyBody, axis: .vertical).lineLimit(3...8)
                } else {
                    TextField(MA("语气（选填）", "Tone (optional)", "Tono (opcional)"), text: rule.tone)
                    TextField(MA("回复要求（选填）", "Reply instructions (optional)", "Instrucciones (opcionales)"), text: rule.instructions)
                }
                Toggle(MA("自动回复前提醒", "Notify before replying automatically", "Avisar antes de responder"), isOn: rule.remind)
            } else if ["move", "save", "attachments"].contains(rule.wrappedValue.action) {
                HStack {
                    TextField(rule.wrappedValue.action == "move" ? MA("邮箱文件夹", "Mail folder", "Carpeta de correo") : MA("保存位置", "Save location", "Ubicación"), text: rule.destination)
                    if rule.wrappedValue.action != "move" {
                        Button(T("浏览……")) {
                            if let url = agentPick(directory: true).first { rule.destination.wrappedValue = url.path }
                        }
                    }
                }
            }
        }.padding(.vertical, 6)
        .onChange(of: RuleFingerprint(rule.wrappedValue.data)) { _, _ in changed() }
    }

    private struct RuleFingerprint: Equatable {
        let data: Data?
        init(_ values: [String: Any]) { data = try? JSONSerialization.data(withJSONObject: values, options: .sortedKeys) }
    }

    private var fingerprint: [RuleFingerprint] { rules.map { RuleFingerprint($0.data) } }
    private var dirty: Bool { loaded && fingerprint != baseline }
    private var valid: Bool { loaded && rules.allSatisfy(\.valid) }
    private func changed() { saved = false; results = [] }
    private func move(_ id: UUID, _ offset: Int) {
        guard let index = rules.firstIndex(where: { $0.id == id }), rules.indices.contains(index + offset) else { return }
        rules.swapAt(index, index + offset)
        changed()
    }
    private func load() async {
        guard let result = await tools.perform("mail_agent", ["op": "rules"]) else { return }
        rules = (result["rules"] as? [[String: Any]] ?? []).map(AgentRule.init)
        baseline = fingerprint
        loaded = true
    }
    private func save() async {
        guard valid && dirty else { return }
        if await tools.perform("mail_agent", ["op": "rules_save", "rules": rules.map(\.data)]) != nil {
            saved = true
            baseline = fingerprint
        }
    }
    private func preview() async {
        guard let result = await tools.perform("mail_agent", ["op": "rules_preview", "rules": rules.map(\.data)]) else { return }
        if let matches = result["matches"] as? [[String: Any]], !matches.isEmpty {
            results = matches.map { row in
                [row["mailbox"], row["subject"], row["action"]].compactMap { $0 as? String }.joined(separator: " · ")
            }
        } else { results = [MA("没有匹配的邮件", "No matching messages", "No hay correos que coincidan")] }
    }
}
