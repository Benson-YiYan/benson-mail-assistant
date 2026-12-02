import SwiftUI

private typealias ToolState<Value> = SwiftUI.State<Value>
import AppKit

struct ContentView: View {
    @ObservedObject private var language = AppLanguage.shared
    @ObservedObject private var updater = AppUpdater.shared
    @ObservedObject var store: MailStore
    @ToolState private var showStatusError = false
    @Environment(\.openWindow) private var openWindow
    var body: some View {
        HSplitView {
            VStack(alignment: .leading, spacing: 0) {
                Label(T("邮件小秘书"), systemImage: "envelope.fill")
                    .font(.headline)
                    .padding(.horizontal, 20)
                    .padding(.top, 22)
                    .padding(.bottom, 12)
                WorkspaceNavigationList(selection: Binding<WorkspacePage?>(get: { store.workspacePage }, set: { if let page = $0 { store.settingsDraft.navigate(page) } }))
                Divider()
                VStack(alignment: .leading, spacing: 10) {
                    Button(T("打开报告文件夹"), systemImage: "folder") { store.openFolder() }
                    Button(T("退出邮件小秘书"), systemImage: "power") { NSApp.terminate(nil) }
                    Text(T("无新邮件不调用 AI"))
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                        .padding(.top, 4)
                }
                .buttonStyle(.borderless)
                .padding(16)
            }.frame(minWidth: 175, idealWidth: 190, maxWidth: 230)
            VStack(spacing: 0) {
                HStack(spacing: 16) {
                    VStack(alignment: .leading, spacing: 5) {
                        Text(store.workspacePage.title).font(.title2.bold())
                        HStack { Label(T(store.statusTitle), systemImage: store.statusIcon); Text(T("最近检查：\(T(store.lastCheck))")) }.font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    HStack(spacing: 8) {
                        Button { store.toggle() } label: {
                            Image(systemName: store.settings.enabled ? "pause.fill" : "play.fill")
                                .frame(width: 20, height: 20)
                        }
                        .disabled(store.working)
                        .help(T(store.settings.enabled ? "暂停监听" : "开始监听"))
                        .accessibilityLabel(T(store.settings.enabled ? "暂停监听" : "开始监听"))
                        Button { store.toggleNotifications() } label: {
                            Image(systemName: store.settings.notifications_enabled ? "bell" : "bell.slash")
                                .frame(width: 20, height: 20)
                        }
                        .help(T(store.settings.notifications_enabled ? "暂停系统通知" : "开启系统通知") + " · " + T("只控制系统通知，邮件监听和总结继续运行。"))
                        .accessibilityLabel(T(store.settings.notifications_enabled ? "暂停系统通知" : "开启系统通知"))
                        Button { store.checkNow() } label: {
                            Image(systemName: "arrow.clockwise")
                                .frame(width: 20, height: 20)
                        }
                        .disabled(!store.settings.enabled || store.working || store.checkRequested || store.status.phase == "analyzing" || store.status.phase == "checking")
                        .help(T(store.checkRequested ? "检查中…" : "立即检查"))
                        .accessibilityLabel(T(store.checkRequested ? "检查中…" : "立即检查"))
                    }
                    .buttonStyle(.bordered)
                }
                .padding(.horizontal, 20)
                .padding(.vertical, 12)
                if !store.checkFeedback.isEmpty { Text(T(store.checkFeedback)).font(.caption).foregroundStyle(.secondary).frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 18).padding(.bottom, 8) }
                if let subject = store.status.current_subject, store.status.phase == "analyzing" {
                    HStack { ProgressView().controlSize(.small); Text(subject).lineLimit(1); Spacer() }.padding(.horizontal, 18).padding(.bottom, 8)
                }
            if !updater.completionNotice.isEmpty {
                HStack {
                    VStack(alignment: .leading) {
                        Text(T(updater.completionNotice)).font(.headline)
                        ScrollView { Text(T(updater.detail)).font(.caption).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading) }.frame(maxHeight: 85)
                    }
                    Spacer()
                    Button(T("知道了")) { updater.dismissCompletionNotice() }
                }.padding(12).background(.blue.opacity(0.08))
            }
            if let update = updater.verifiedRelease ?? updater.available {
                HStack {
                    VStack(alignment: .leading) {
                        Text(T("发现新版本") + " " + update.version).font(.headline)
                        Text(update.localizedNotes(for: language.code)).font(.caption).lineLimit(2)
                    }
                    Spacer()
                    UpdateActions(showStatus: true)
                }.padding(12).background(.blue.opacity(0.08))
            }
            if let error = store.status.error, store.settings.enabled {
                VStack(alignment: .leading, spacing: 8) {
                    HStack(spacing: 8) {
                        Image(systemName: "exclamationmark.triangle.fill")
                            .foregroundStyle(.orange)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(T("连接或分析遇到问题，服务会自动重试。"))
                                .font(.caption)
                            Text(T(error).components(separatedBy: .newlines).first ?? "")
                                .font(.system(.caption2, design: .monospaced))
                                .lineLimit(1)
                                .help(T(error))
                        }
                        Spacer(minLength: 8)
                        Button(T("查看具体错误"), systemImage: showStatusError ? "chevron.up" : "chevron.down") {
                            showStatusError.toggle()
                        }
                        .buttonStyle(.borderless)
                    }
                    if showStatusError {
                        ScrollView {
                            Text(T(error))
                                .font(.system(.caption, design: .monospaced))
                                .textSelection(.enabled)
                                .frame(maxWidth: .infinity, alignment: .leading)
                        }
                        .frame(maxHeight: 120)
                    }
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 8)
                .background(Color.orange.opacity(0.09), in: RoundedRectangle(cornerRadius: 6))
                .padding(.horizontal, 20)
                .padding(.bottom, 10)
            }

                Divider()
                ZStack {
                    reportsPage.opacity(store.workspacePage == .reports ? 1 : 0).allowsHitTesting(store.workspacePage == .reports).accessibilityHidden(store.workspacePage != .reports).disabled(store.workspacePage != .reports)
                    StagedSettingsPage(store: store, draft: store.settingsDraft, page: .mailbox).opacity(store.workspacePage == .mailbox ? 1 : 0).allowsHitTesting(store.workspacePage == .mailbox).accessibilityHidden(store.workspacePage != .mailbox).disabled(store.workspacePage != .mailbox)
                    StagedSettingsPage(store: store, draft: store.settingsDraft, page: .ai).opacity(store.workspacePage == .ai ? 1 : 0).allowsHitTesting(store.workspacePage == .ai).accessibilityHidden(store.workspacePage != .ai).disabled(store.workspacePage != .ai)
                    StagedSettingsPage(store: store, draft: store.settingsDraft, page: .general).opacity(store.workspacePage == .general ? 1 : 0).allowsHitTesting(store.workspacePage == .general).accessibilityHidden(store.workspacePage != .general).disabled(store.workspacePage != .general)
                    MailAgentView(base: store.base, offline: store.isTest, active: store.workspacePage == .mailAgent, enterToSend: store.settings.chat_enter_to_send, reviewRequest: store.agentReviewRequest, reportsChanged: store.scanReports)
                        .opacity(store.workspacePage == .mailAgent ? 1 : 0)
                        .allowsHitTesting(store.workspacePage == .mailAgent)
                        .accessibilityHidden(store.workspacePage != .mailAgent)
                        .disabled(store.workspacePage != .mailAgent)
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            }.frame(minWidth: 800, maxWidth: .infinity, maxHeight: .infinity)
        }
        .background(Color(nsColor: .windowBackgroundColor))
        .tint(.blue)
        .onAppear { MailNotifications.shared.showMainWindow = { openWindow(id: "main") } }
        .frame(minWidth: 1000, minHeight: 680)
        .disabled(updater.installing)
        .sheet(isPresented: $store.needsAccountSetup) { SetupView(store: store).interactiveDismissDisabled() }
        .alert(T("邮件小秘书"), isPresented: Binding(get: { store.problem != nil }, set: { if !$0 { store.problem = nil } })) {
            Button(T("知道了")) { store.problem = nil }
        } message: { Text(T(store.problem ?? "")) }
    }
    private var reportsPage: some View {
        VStack(spacing: 0) {
            FilterBar(store: store)
            Divider()
            HSplitView {
                ReportBrowserView(store: store).frame(minWidth: 235, idealWidth: 280, maxWidth: 360)
                VStack(alignment: .leading, spacing: 10) {
                    if let selected = store.selected {
                        HStack(spacing: 10) {
                            VStack(alignment: .leading, spacing: 5) {
                                Text(selected.title).font(.headline).lineLimit(2)
                                Text(selected.receivedLabel).font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer(minLength: 8)
                            Button(T("复制原文"), systemImage: "doc.on.doc") {
                                NSPasteboard.general.clearContents()
                                NSPasteboard.general.setString(store.reportText, forType: .string)
                            }.labelStyle(.iconOnly).help(T("复制原文"))
                            Button(T("打开报告"), systemImage: "arrow.up.right.square") { NSWorkspace.shared.open(selected.url) }
                                .labelStyle(.iconOnly).help(T("打开报告"))
                        }
                        ReportActionsView(store: store, conversation: store.reportConversation, report: selected)
                        VSplitView {
                            // A split pane must have a stable, concrete root. A transparent
                            // Group exposes the Markdown loading/content branches to NSSplitView.
                            VStack(spacing: 0) {
                                if selected.url.pathExtension.lowercased() == "md" { MarkdownReportView(text: store.reportText) }
                                else { ScrollView {
                                    Text(store.reportText).font(.system(size: 14)).lineSpacing(6)
                                        .textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                                } }
                            }.frame(minHeight: 100, maxHeight: .infinity)
                            ReportConversationView(conversation: store.reportConversation, path: selected.id,
                                                  enterToSend: store.settings.chat_enter_to_send)
                                .frame(minHeight: 160, idealHeight: 240, maxHeight: .infinity)
                        }
                    } else {
                        ContentUnavailableView(store.reports.isEmpty ? T("等待第一份报告") : T("没有匹配的邮件"), systemImage: "tray", description: Text(store.reports.isEmpty ? T("新来信会自动整理为六项报告。") : T("试试更换关键词，或重置筛选。")))
                    }
                }.padding(16).frame(minWidth: 380, maxWidth: .infinity, maxHeight: .infinity)
            }

        }
    }
}

private struct ReportActionsView: View {
    @ObservedObject private var language = AppLanguage.shared
    @ObservedObject var store: MailStore
    @ObservedObject var conversation: ReportConversationStore
    let report: Report
    @ToolState private var showReply = false
    @ToolState private var showOriginal = false
    var body: some View {
        HStack(spacing: 8) {
            Button(T("重新总结"), systemImage: "sparkles") {
                let path = report.id
                Task { await conversation.regenerate(path) { original, url, text in store.applyRegeneratedReport(original, url: url, text: text) } }
            }.disabled(conversation.state(report.id).busy).accessibilityIdentifier("mail-report-regenerate")
            Button(T("回复"), systemImage: "arrowshape.turn.up.left") { showReply = true }
                .accessibilityIdentifier("mail-report-reply")
                .sheet(isPresented: $showReply) { ReplyDraftView(store: store, report: report).tint(.blue) }
            Button(T("原文"), systemImage: "doc.text") { showOriginal = true }
                .accessibilityIdentifier("mail-report-original")
                .sheet(isPresented: $showOriginal) { OriginalMailView(report: report).tint(.blue) }
            Spacer(minLength: 0)
        }
    }
}
