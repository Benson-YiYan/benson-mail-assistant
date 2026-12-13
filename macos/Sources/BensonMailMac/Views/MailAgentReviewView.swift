import SwiftUI

struct MailAgentReviewView: View {
    @ObservedObject var tools: AssistantTools
    @Environment(\.dismiss) private var dismiss
    @AgentState private var drafts: [[String: Any]] = []
    @AgentState private var journal: [[String: Any]] = []
    @AgentState private var mode = "drafts"
    @AgentState private var selected = ""
    @AgentState private var loaded = false

    @AgentState private var editedAttachments: [String: [String]] = [:]
    @AgentState private var edits: [String: [String: String]] = [:]

    private func fields(_ draft: [String: Any]) -> [String: String] {
        ["recipient": draft["recipient"] as? String ?? "", "subject": draft["subject"] as? String ?? "",
         "body": draft["body"] as? String ?? draft["draft"] as? String ?? ""]
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Picker(MA("来信规则", "Incoming mail rules", "Reglas de correo entrante"), selection: $mode) {
                Text(MA("待审核回复", "Replies to review", "Respuestas pendientes")).tag("drafts")
                Text(MA("自动操作记录", "Automation log", "Registro de automatización")).tag("log")
            }.pickerStyle(.segmented).labelsHidden()
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity)
            reviewContent
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                .layoutPriority(1)
            if !tools.error.isEmpty { Text(T(tools.error)).foregroundStyle(.red).textSelection(.enabled) }
            HStack {
                if tools.busy { ProgressView().controlSize(.small) }
                Button(MA("刷新", "Refresh", "Actualizar")) { Task { await load() } }
                Spacer()
                Button(T("关闭")) { dismiss() }
            }
        }.padding(18).frame(width: 760, height: 480)
        .disabled(tools.busy)
        .task(id: mode) { await load() }
    }

    @ViewBuilder
    private var reviewContent: some View {
        if mode == "drafts" {
            if loaded && drafts.isEmpty {
                ContentUnavailableView(MA("没有待审核的回复", "No replies to review", "No hay respuestas pendientes"), systemImage: "tray")
            } else {
                HSplitView {
                    List(selection: $selected) {
                        ForEach(drafts.indices, id: \.self) { index in
                            let row = drafts[index]
                            VStack(alignment: .leading) {
                                Text(row["subject"] as? String ?? "").lineLimit(2)
                                Text(row["recipient"] as? String ?? "").font(.caption).foregroundStyle(.secondary)
                            }.tag(row["id"] as? String ?? "")
                        }
                    }.frame(minWidth: 180, idealWidth: 240)
                    if let draft = drafts.first(where: { $0["id"] as? String == selected }) {
                        draftDetail(draft).frame(minWidth: 350, maxWidth: .infinity, maxHeight: .infinity)
                    }
                }
            }
        } else {
            List {
                ForEach(journal.indices, id: \.self) { index in
                    let row = journal[index]
                    VStack(alignment: .leading, spacing: 5) {
                        Text(row["subject"] as? String ?? "").font(.callout.bold())
                        Text(["time", "mailbox", "action", "status", "error"].compactMap { row[$0] as? String }.joined(separator: " · "))
                            .font(.caption).foregroundStyle(.secondary)
                    }.textSelection(.enabled)
                }
            }
        }
    }

    private func draftDetail(_ draft: [String: Any]) -> some View {
        let id = draft["id"] as? String ?? ""
        let saved = fields(draft)
        let current = edits[id] ?? saved
        let originalFiles = draft["attachments"] as? [String] ?? []
        let files = Binding<[String]>(get: { editedAttachments[id] ?? originalFiles }, set: { editedAttachments[id] = $0 })
        func field(_ name: String) -> Binding<String> {
            Binding(get: { (edits[id] ?? saved)[name] ?? "" }, set: { value in
                var updated = edits[id] ?? saved
                updated[name] = value
                edits[id] = updated == saved ? nil : updated
            })
        }
        let hasTemplate = !(draft["eml_template"] as? String ?? "").isEmpty
        let valid = current.allSatisfy { key, value in (key == "body" && hasTemplate) || !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
        return VStack(alignment: .leading, spacing: 10) {
            Text(MA("发件邮箱", "Sending mailbox", "Buzón remitente") + "  " + (draft["mailbox"] as? String ?? ""))
            if let names = draft["imported_attachments"] as? [String], !names.isEmpty {
                Text(MA("EML 内置附件", "Attachments in EML", "Adjuntos del EML") + "：" + names.joined(separator: " · "))
            }
            TextField(MA("收件人", "Recipient", "Destinatario"), text: field("recipient"))
            TextField(MA("主题", "Subject", "Asunto"), text: field("subject"))
            MailAttachmentPicker(paths: files)
            TextEditor(text: field("body"))
                .accessibilityLabel(MA("正文", "Message body", "Cuerpo del mensaje"))
                .border(.secondary.opacity(0.3))
            HStack {
                Button(MA("丢弃草稿", "Discard draft", "Descartar borrador"), role: .destructive) {
                    if agentConfirm(MA("丢弃这封邮件草稿？", "Discard this email draft?", "¿Descartar este borrador?")) { review(draft, confirmed: false) }
                }
                Spacer()
                Button(MA("保存草稿", "Save draft", "Guardar borrador")) { review(draft, confirmed: nil) }
                    .disabled(!valid || (current == saved && files.wrappedValue == originalFiles))
                Button(MA("确认发送", "Confirm send", "Confirmar envío")) { review(draft, confirmed: true) }
                    .buttonStyle(.borderedProminent).disabled(!valid)
            }
        }.padding(10)
    }

    private func load() async {
        if mode == "drafts" {
            guard let result = await tools.perform("mail_agent", ["op": "rules_pending"]) else { return }
            drafts = result["drafts"] as? [[String: Any]] ?? []
            if !drafts.contains(where: { $0["id"] as? String == selected }) { selected = drafts.first?["id"] as? String ?? "" }
            loaded = true
        } else if let result = await tools.perform("mail_agent", ["op": "rules_log"]) {
            journal = result["entries"] as? [[String: Any]] ?? []
        }
    }

    private func review(_ draft: [String: Any], confirmed: Bool?) {
        guard let id = draft["id"] as? String else { return }
        var request: [String: Any] = ["op": confirmed == nil ? "rules_draft_save" : "rules_review", "id": id,
                                      "conversation_id": draft["conversation_id"] as? String ?? ""]
        if let confirmed { request["confirmed"] = confirmed }
        if confirmed != false {
            var payload: [String: Any] = (edits[id] ?? fields(draft)).mapValues { $0 as Any }
            payload["attachments"] = editedAttachments[id] ?? (draft["attachments"] as? [String] ?? [])
            request["edits"] = payload
        }
        Task {
            if await tools.perform("mail_agent", request) != nil {
                edits[id] = nil
                editedAttachments[id] = nil
                await load()
            }
        }
    }
}

struct MailAttachmentPicker: View {
    @Binding var paths: [String]
    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Button(MA("添加附件", "Add attachments", "Añadir adjuntos"), systemImage: "paperclip") {
                for url in agentPick(multiple: true) where paths.count < 10 && !paths.contains(url.path) { paths.append(url.path) }
            }.disabled(paths.count >= 10)
            if !paths.isEmpty {
                ScrollView(.horizontal) {
                    HStack {
                        ForEach(paths, id: \.self) { path in
                            Button(URL(fileURLWithPath: path).lastPathComponent, systemImage: "xmark.circle") { paths.removeAll { $0 == path } }
                        }
                    }
                }
            }
        }
    }
}
