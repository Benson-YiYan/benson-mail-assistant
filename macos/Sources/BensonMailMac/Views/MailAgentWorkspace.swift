import SwiftUI
import AppKit

struct MailAgentWorkspace: View {
    @ObservedObject var tools: AssistantTools
    let report: String
    @Environment(\.dismiss) private var dismiss
    @ObservedObject private var language = AppLanguage.shared
    @AgentState private var root = ""
    @AgentState private var retainedFiles: [String] = []
    @AgentState private var directory = ""
    @AgentState private var entries: [[String: Any]] = []

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(MA("工作区", "Workspace", "Espacio de trabajo")).font(.title2.bold())
                Spacer()
                Button(MA("更改位置", "Change location", "Cambiar ubicación")) {
                    guard let url = agentPick(directory: true).first else { return }
                    guard agentConfirm(MA("将工作区文件迁移到选定位置？", "Move workspace files to the chosen location?", "¿Mover los archivos a la ubicación seleccionada?")) else { return }
                    mutate("workspace_migrate", ["destination": url.path], reset: true)
                }
            }
            Text(root).font(.caption).foregroundStyle(.secondary).textSelection(.enabled)
            HStack {
                Button {
                    directory = directory.split(separator: "/").dropLast().joined(separator: "/")
                    Task { await load() }
                } label: { Label(MA("上一级", "Go up", "Subir"), systemImage: "arrow.up") }
                    .disabled(directory.isEmpty)
                Text(directory.isEmpty ? "/" : directory).lineLimit(1)
                Spacer()
                Button(MA("新建文件夹", "New folder", "Nueva carpeta")) {
                    if let name = agentName() { mutate("workspace_create", ["path": relative(name)]) }
                }
                Button(MA("导入文件", "Import files", "Importar archivos")) {
                    let urls = agentPick(multiple: true)
                    if !urls.isEmpty { mutate("workspace_import", ["path": directory, "files": urls.map(\.path)]) }
                }
                Menu(MA("存入选中的邮件", "Store selected message", "Guardar correo seleccionado")) {
                    Button(MA("报告", "Report", "Informe")) { store("report") }
                    Button(MA("原文", "Original", "Original")) { store("original") }
                }.disabled(report.isEmpty)
            }
            List {
                ForEach(entries.indices, id: \.self) { index in
                    let row = entries[index]
                    let name = row["name"] as? String ?? ""
                    let path = row["path"] as? String ?? ""
                    let isDirectory = row["is_dir"] as? Bool ?? false
                    Button {
                        if isDirectory { directory = path; Task { await load() } }
                        else if !root.isEmpty {
                            NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: root).appendingPathComponent(path)])
                        }
                    } label: {
                        Label(name, systemImage: isDirectory ? "folder" : "doc")
                            .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
                    }.buttonStyle(.plain)
                    .contextMenu {
                        Button(MA("重命名", "Rename", "Cambiar nombre")) {
                            if let name = agentName(name) {
                                mutate("workspace_rename", ["path": path, "destination": relative(name)])
                            }
                        }
                        Button(T("删除"), role: .destructive) {
                            guard agentConfirm(MA("删除所选工作区项目？", "Delete the selected workspace item?", "¿Eliminar el elemento seleccionado?")) else { return }
                            mutate("workspace_delete", ["path": path, "confirmed": true])
                        }
                    }
                }
            }
            if !retainedFiles.isEmpty {
                Text(MA("这些文件仍保留在旧位置", "These files remain at the previous location", "Estos archivos siguen en la ubicación anterior")).font(.caption.bold())
                Text(retainedFiles.joined(separator: "\n")).font(.caption).textSelection(.enabled).lineLimit(5)
            }
            if !tools.error.isEmpty { Text(T(tools.error)).foregroundStyle(.red).textSelection(.enabled) }
            HStack {
                if tools.busy { ProgressView().controlSize(.small) }
                Spacer()
                Button(T("关闭")) { dismiss() }
            }
        }.padding(18).frame(width: 740, height: 510).disabled(tools.busy)
        .task { await load() }
    }

    private func relative(_ name: String) -> String { directory.isEmpty ? name : directory + "/" + name }
    private func run(_ op: String, _ values: [String: Any]) async -> [String: Any]? {
        await tools.perform("mail_agent", values.merging(["op": op]) { _, op in op })
    }
    private func load() async {
        guard let result = await run("workspace", ["path": directory]) else { return }
        root = result["root"] as? String ?? result["path"] as? String ?? ""
        let rows = result["entries"] as? [[String: Any]] ?? []
        entries = rows.filter { row in
            guard let path = row["path"] as? String else { return false }
            return path.split(separator: "/").dropLast().joined(separator: "/") == directory
        }
    }
    private func mutate(_ op: String, _ data: [String: Any], reset: Bool = false) {
        Task {
            guard let result = await run(op, data) else { return }
            retainedFiles = result["retained"] as? [String] ?? []
            if reset { directory = "" }
            await load()
        }
    }
    private func store(_ kind: String) {
        mutate("workspace_store", ["path": directory, "report": report, "kind": kind])
    }
}
