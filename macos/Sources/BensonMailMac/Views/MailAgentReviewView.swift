import SwiftUI

struct MailAgentReviewView: View {
    @ObservedObject var tools: AssistantTools
    @Environment(\.dismiss) private var dismiss
    @AgentState private var drafts: [[String: Any]] = []
    @AgentState private var journal: [[String: Any]] = []
    @AgentState private var mode = "drafts"
    @AgentState private var selected = ""
    @AgentState private var loaded = false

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
                        Text(["time", "mailbox", "action", "status"].compactMap { row[$0] as? String }.joined(separator: " · "))
                            .font(.caption).foregroundStyle(.secondary)
                    }.textSelection(.enabled)
                }
            }
        }
    }

    private func draftDetail(_ draft: [String: Any]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(MA("发件邮箱", "Sending mailbox", "Buzón remitente") + "  " + (draft["mailbox"] as? String ?? ""))
            Text(MA("收件人", "Recipient", "Destinatario") + "  " + (draft["recipient"] as? String ?? ""))
            Text(MA("标题", "Subject", "Asunto") + "  " + (draft["subject"] as? String ?? ""))
            Divider()
            ScrollView {
                Text(draft["body"] as? String ?? draft["draft"] as? String ?? "")
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            HStack {
                Button(MA("丢弃草稿", "Discard draft", "Descartar borrador"), role: .destructive) {
                    if agentConfirm(MA("丢弃这条自动回复草稿？", "Discard this automatic reply draft?", "¿Descartar este borrador de respuesta automática?")) { review(false) }
                }
                Spacer()
                Button(MA("确认发送", "Confirm send", "Confirmar envío")) { review(true) }
                    .buttonStyle(.borderedProminent)
            }
        }.padding(10).textSelection(.enabled)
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

    private func review(_ confirmed: Bool) {
        guard let draft = drafts.first(where: { $0["id"] as? String == selected }) else { return }
        Task {
            if await tools.perform("mail_agent", ["op": "rules_review", "id": selected, "confirmed": confirmed,
                "conversation_id": draft["conversation_id"] as? String ?? ""]) != nil {
                await load()
            }
        }
    }
}
