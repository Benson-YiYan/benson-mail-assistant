import SwiftUI

private typealias NotesEditorState<Value> = SwiftUI.State<Value>

struct AgentNotesEditor: View {
    @ObservedObject var tools: AssistantTools
    @Environment(\.dismiss) private var dismiss
    @NotesEditorState private var selected = "memory.md"
    @NotesEditorState private var memory = ""
    @NotesEditorState private var instructions = ""
    @NotesEditorState private var memoryRevision = ""
    @NotesEditorState private var instructionsRevision = ""
    @NotesEditorState private var loaded = false
    private var text: Binding<String> {
        selected == "memory.md" ? $memory : $instructions
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(MA("记忆与指令", "Memory & instructions", "Memoria e instrucciones")).font(.title2.bold())
                Spacer()
                Button(T("关闭")) { dismiss() }.disabled(tools.busy)
            }
            Text(MA("memory.md 保存长期记忆，agent.md 保存自定义指令。新对话会自动载入；修改后下一轮生效。", "memory.md stores long-term memory; agent.md stores custom instructions. New chats load them automatically; edits apply on the next turn.", "memory.md guarda memoria; agent.md guarda instrucciones. Se cargan en nuevos chats y los cambios se aplican en el siguiente turno.")).font(.caption).foregroundStyle(.secondary)
            Picker("", selection: $selected) {
                Text("memory.md").tag("memory.md")
                Text("agent.md").tag("agent.md")
            }.pickerStyle(.segmented)
            TextEditor(text: text).font(.system(.body, design: .monospaced)).disabled(!loaded || tools.busy)
            HStack {
                Button(MA("重新载入", "Reload", "Recargar")) { Task { await load() } }.disabled(tools.busy)
                Spacer()
                Button(T("保存")) { Task { await save() } }.disabled(!loaded || tools.busy)
            }
            ToolStatus(tools: tools)
        }.padding(20).frame(width: 720, height: 560).task { await load() }
    }
    private func load() async {
        if let value = await tools.perform("mail_agent", ["op": "agent_notes"]) {
            memory = value["memory.md"] as? String ?? ""
            instructions = value["agent.md"] as? String ?? ""
            memoryRevision = value["memory.md_revision"] as? String ?? ""
            instructionsRevision = value["agent.md_revision"] as? String ?? ""
            if let errors = value["errors"] as? [String: String], !errors.isEmpty { tools.error = errors.values.sorted().joined(separator: "\n") }
            loaded = true
        }
    }
    private func save() async {
        let name = selected
        if let value = await tools.perform("mail_agent", ["op": "agent_notes_save", "name": name,
            "text": name == "memory.md" ? memory : instructions,
            "revision": name == "memory.md" ? memoryRevision : instructionsRevision]) {
            if name == "memory.md" { memoryRevision = value["memory.md_revision"] as? String ?? memoryRevision }
            else { instructionsRevision = value["agent.md_revision"] as? String ?? instructionsRevision }
            tools.notice = T("已保存")
        }
    }
}
