import AppKit
import SwiftUI
import UniformTypeIdentifiers

private typealias BrowserState<Value> = SwiftUI.State<Value>

struct ReportBrowserView: View {
    @ObservedObject private var language = AppLanguage.shared
    @ObservedObject var store: MailStore
    @AppStorage("report-tree-enabled") private var treeEnabled = false
    @BrowserState private var path: [String] = []
    @BrowserState private var showMultiSummary = false
    @BrowserState private var reportActionError = ""
    @BrowserState private var batchMode = false
    @BrowserState private var selectedReportIDs: Set<String> = []
    @ObservedObject private var tools: AssistantTools

    init(store: MailStore) {
        self.store = store
        self.tools = store.assistantTools
    }

    private var batchSelection: [Report] { visible.filter { selectedReportIDs.contains($0.id) } }
    private var deleteLabel: String { MA("删除报告", "Delete report", "Eliminar informe") }
    private var trashLabel: String { MA("移到邮箱垃圾箱", "Move to mailbox Trash", "Mover a la papelera del buzón") }

    private var visible: [Report] { treeEnabled ? ReportTree.reports(store.filteredReports, in: path, levels: store.reportTreeLevels) : store.filteredReports }
    private func folderLabel(_ key: String, level: Int, parent: [String] = []) -> String {
        guard store.reportTreeLevels.indices.contains(level) else { return key }
        return ReportTree.displayLabel(key, dimension: store.reportTreeLevels[level], levels: store.reportTreeLevels, parent: parent)
    }
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                Text(T("邮件报告")).font(.headline)
                Spacer()
                if batchMode {
                    Button(selectedReportIDs.count == visible.count && !visible.isEmpty
                           ? MA("取消全选", "Deselect all", "Deseleccionar todo")
                           : MA("全选", "Select all", "Seleccionar todo")) {
                        if selectedReportIDs.count == visible.count { selectedReportIDs.removeAll() }
                        else { selectedReportIDs = Set(visible.map(\.id)) }
                    }.disabled(visible.isEmpty || tools.busy)

                    Menu(MA("批量操作", "Batch actions", "Acciones en lote")) {
                        reportBatchActions()
                    }
                    .disabled(batchSelection.isEmpty || tools.busy)
                    .accessibilityIdentifier("report-batch-menu")
                    Button(MA("完成", "Done", "Listo")) { batchMode = false; selectedReportIDs.removeAll() }
                        .disabled(tools.busy)
                } else {
                    Button(T("多选总结"), systemImage: "square.stack.3d.up") { showMultiSummary = true }
                        .disabled(store.reports.allSatisfy { ReportTree.isMultiSummary($0) })
                        .accessibilityIdentifier("multi-summary-open")
                }
                Toggle(T("报告树"), isOn: $treeEnabled).toggleStyle(.switch).controlSize(.small)
                    .accessibilityIdentifier("report-tree-toggle")
                    .help(store.reportTreeLevels.map(\.label).joined(separator: " → "))
            }.padding(.horizontal, 14).padding(.vertical, 12)
            if treeEnabled {
                HStack(spacing: 8) {
                    Button {
                        if !path.isEmpty { path.removeLast() }
                    } label: {
                        Image(systemName: "arrow.up")
                            .frame(width: 20, height: 20)
                    }
                    .disabled(path.isEmpty)
                    .help(T("上一级"))
                    .accessibilityLabel(T("上一级"))
                    .accessibilityIdentifier("report-tree-up")
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 5) {
                            Button(T("全部邮箱")) { path = [] }.buttonStyle(.link)
                            ForEach(Array(path.enumerated()), id: \.offset) { item in
                                Image(systemName: "chevron.right").font(.caption2).foregroundStyle(.secondary)
                                Button(folderLabel(item.element, level: item.offset, parent: Array(path.prefix(item.offset)))) {
                                    path = Array(path.prefix(item.offset + 1))
                                }
                                .buttonStyle(.link)
                            }
                        }
                        .font(.caption)
                        .lineLimit(1)
                        .fixedSize(horizontal: true, vertical: false)
                    }
                }
                .controlSize(.small)
                .padding(.horizontal, 14)
                .padding(.bottom, 8)
            }
            if treeEnabled && path.count < store.reportTreeLevels.count {
                List {
                    ForEach(ReportTree.folders(store.filteredReports, in: path, levels: store.reportTreeLevels)) { folder in
                        Button { path.append(folder.key) } label: {
                            HStack(spacing: 9) {
                                Image(systemName: "folder.fill").foregroundStyle(.blue)
                                Text(folderLabel(folder.key, level: path.count, parent: path)).lineLimit(2)
                                Spacer(minLength: 4)
                                Text("\(folder.count)").font(.caption).foregroundStyle(.secondary)
                                Image(systemName: "chevron.right").font(.caption).foregroundStyle(.secondary)
                            }.padding(.vertical, 5).frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
                        }.buttonStyle(.plain).accessibilityIdentifier("report-tree-folder-\(folder.key)")
                    }
                }.listStyle(.sidebar)
            } else {
                List(selection: Binding(get: { store.selected?.id }, set: { id in
                    if !batchMode, let report = visible.first(where: { $0.id == id }) { store.select(report) }
                })) {
                    ForEach(visible) { report in
                        Group {
                            if batchMode {
                                Toggle(isOn: Binding(get: { selectedReportIDs.contains(report.id) }, set: { selected in
                                    if selected { selectedReportIDs.insert(report.id) }
                                    else { selectedReportIDs.remove(report.id) }
                                })) { reportLabel(report) }
                                    .toggleStyle(.checkbox)
                                    .disabled(tools.busy)
                            } else {
                                reportLabel(report)
                            }
                        }.padding(.vertical, 3).tag(report.id)
                            .contextMenu {
                                reportContextActions(report)
                            }
                    }
                }.listStyle(.sidebar)
            }
            if store.filteredReports.isEmpty {
                Text(store.reports.isEmpty ? T("新邮件的六项报告会出现在这里") : T("没有符合筛选条件的邮件"))
                    .font(.caption).foregroundStyle(.secondary).padding(14)
            }
        }
        .onChange(of: store.reportTreeLevels) { _, levels in path = []; treeEnabled = !levels.isEmpty }
        .onChange(of: treeEnabled) { _, _ in path = [] }
        .onChange(of: store.filteredReports.map(\.id)) { _, _ in path = ReportTree.validPath(path, in: store.filteredReports, levels: store.reportTreeLevels) }
        .onChange(of: visible.map(\.id)) { _, ids in selectedReportIDs.formIntersection(ids) }
        .onChange(of: path) { _, _ in selectedReportIDs.removeAll() }
        .onChange(of: treeEnabled) { _, _ in selectedReportIDs.removeAll() }
        .sheet(isPresented: $showMultiSummary) { MultiSummaryView(store: store) }
        .alert(MA("报告操作失败", "Report action failed", "Falló la acción del informe"),
               isPresented: Binding(get: { !reportActionError.isEmpty }, set: { if !$0 { reportActionError = "" } })) {
            Button(T("关闭"), role: .cancel) { reportActionError = "" }
        } message: { Text(reportActionError) }
    }

    // Shared production menu contents can also be mounted by offline startup tests.
    @ViewBuilder func reportBatchActions() -> some View {
        Button(MA("导出邮件", "Export email", "Exportar correo"), systemImage: "square.and.arrow.up") { exportBatch() }
            .accessibilityIdentifier("report-batch-export-eml")
        Divider()
        Button(deleteLabel, role: .destructive) { performBatch(original: false) }
        Button(trashLabel, role: .destructive) { performBatch(original: true) }
            .disabled(batchSelection.contains { ReportTree.isMultiSummary($0) || !$0.originalMessageAvailable })
    }

    @ViewBuilder func reportContextActions(_ report: Report) -> some View {
        Button(MA("多选", "Select multiple", "Selección múltiple")) {
            batchMode = true
            selectedReportIDs.insert(report.id)
        }.disabled(tools.busy)
        if !batchMode {
            Divider()
            Button(MA("导出邮件", "Export email", "Exportar correo"), systemImage: "square.and.arrow.up") { exportEmail(report) }
                .accessibilityIdentifier("report-export-eml")
                .disabled(ReportTree.isMultiSummary(report))
            Button(deleteLabel, role: .destructive) { performReportAction(report, original: false) }
            Button(trashLabel, role: .destructive) { performReportAction(report, original: true) }
                .disabled(ReportTree.isMultiSummary(report))
        }
    }

    private func reportLabel(_ report: Report) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(report.title).lineLimit(1)
            if !report.sender.isEmpty { Text(report.sender).font(.caption).foregroundStyle(.secondary).lineLimit(1) }
            Text(report.receivedLabel).font(.caption).foregroundStyle(.secondary).lineLimit(1)
        }
    }

    private func exportEmail(_ report: Report) {
        guard !tools.busy else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "eml") ?? .data]
        panel.canCreateDirectories = true
        let title = String(report.title.prefix(120)).replacingOccurrences(of: "/", with: "_")
            .replacingOccurrences(of: ":", with: "_")
        panel.nameFieldStringValue = (title.isEmpty ? "email" : title) + ".eml"
        guard panel.runModal() == .OK, let destination = panel.url else { return }
        Task {
            if await tools.perform("export_eml", ["path": report.id, "destination": destination.path]) != nil {
                tools.notice = MA("邮件已导出", "Email exported", "Correo exportado") + " · " + destination.path
                NSWorkspace.shared.activateFileViewerSelecting([destination])
            } else { reportActionError = tools.error }
        }
    }

    private func exportBatch() {
        let selection = batchSelection
        guard !tools.busy, !selection.isEmpty, let directory = agentPick(directory: true).first else { return }
        Task {
            guard let result = await tools.perform("batch_report_action", ["operation": "export_eml", "paths": selection.map(\.id), "directory": directory.path]) else {
                reportActionError = tools.error
                return
            }
            let completed = result["completed"] as? [String] ?? []
            tools.notice = MA("已导出 \(completed.count) 封邮件", "Exported \(completed.count) emails", "Se exportaron \(completed.count) correos")
            let failures = result["failures"] as? [[String: String]] ?? []
            if !failures.isEmpty {
                reportActionError = failures.map { failure in
                    let title = selection.first { $0.id == failure["path"] }?.title ?? ""
                    return title + " · " + (failure["error"] ?? "")
                }.joined(separator: "\n")
            }
            if !completed.isEmpty { NSWorkspace.shared.open(directory) }
        }
    }

    private func performBatch(original: Bool) {
        let selection = batchSelection
        guard !tools.busy, !selection.isEmpty,
              !original || selection.allSatisfy({ !ReportTree.isMultiSummary($0) && $0.originalMessageAvailable }) else { return }
        let count = selection.count
        let prompt = original
            ? MA("将所选的 \(count) 封邮件原件移到邮箱垃圾箱？", "Move \(count) selected original emails to mailbox Trash?", "¿Mover \(count) mensajes originales a la papelera del buzón?")
            : MA("将所选的 \(count) 份报告移到废纸篓？", "Move \(count) selected reports to Trash?", "¿Mover \(count) informes a la papelera?")
        guard agentConfirm(prompt) else { return }
        Task {
            let operation = original ? "trash_report_original" : "delete_report"
            guard let result = await tools.perform("batch_report_action", ["operation": operation, "paths": selection.map(\.id)]) else {
                reportActionError = tools.error.isEmpty ? T("操作失败，请重试。") : tools.error
                return
            }
            let completed = result["completed"] as? [String] ?? []
            selectedReportIDs.subtract(completed)
            if !original && !completed.isEmpty { store.scanReports() }
            let failures = result["failures"] as? [[String: String]] ?? []
            if !failures.isEmpty {
                reportActionError = failures.map { failure in
                    let title = selection.first { $0.id == failure["path"] }?.title ?? ""
                    return title + " · " + (failure["error"] ?? "")
                }.joined(separator: "\n")
            }
        }
    }

    private func performReportAction(_ report: Report, original: Bool) {
        let prompt = original
            ? MA("将这封邮件的原件移到邮箱垃圾箱？", "Move this original email to mailbox Trash?", "¿Mover el correo original a la papelera del buzón?")
            : MA("将这份本地报告移到废纸篓？", "Move this local report to Trash?", "¿Mover este informe local a la papelera?")
        guard !tools.busy, agentConfirm(prompt + "\n\n" + report.title) else { return }
        Task {
            if await tools.perform(original ? "trash_report_original" : "delete_report", ["path": report.id]) != nil {
                if !original { store.scanReports() }
            } else {
                reportActionError = tools.error.isEmpty ? T("操作失败，请重试。") : tools.error
            }
        }
    }
}
