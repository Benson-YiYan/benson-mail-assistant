import SwiftUI
import AppKit

enum WorkspacePage: String, CaseIterable, Identifiable {
    case reports = "邮件报告", mailAgent = "小秘书", mailbox = "邮箱与检查", ai = "AI 服务", general = "通用设置"
    var title: String { self == .mailAgent ? MA("小秘书", "MailAgent", "Agente de correo") : T(rawValue) }
    var id: String { rawValue }
    var icon: String { switch self { case .reports: "tray"; case .mailAgent: "bubble.left.and.text.bubble.right"; case .mailbox: "envelope.badge"; case .ai: "sparkles"; case .general: "gearshape" } }
}

struct WorkspaceNavigationRow: View {
    // ForEach keeps stable page identities. Each retained row must observe the
    // language itself, rather than relying on its parent's body being rebuilt.
    @ObservedObject private var language = AppLanguage.shared
    let page: WorkspacePage
    let selected: Bool
    var body: some View {
        Label {
            Text(page.title).fontWeight(selected ? .semibold : .regular)
        } icon: {
            Image(systemName: page.icon)
                .foregroundStyle(selected ? Color.blue : Color.secondary)
                .frame(width: 20)
        }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 12)
            .padding(.vertical, 9)
            .background(selected ? Color.blue.opacity(0.18) : Color.clear,
                        in: RoundedRectangle(cornerRadius: 6))
            .id(page.id + ":" + language.code)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(page.title)
            .accessibilityIdentifier("workspace-nav-" + page.id)
    }
}

struct WorkspaceNavigationList: View {
    @Binding var selection: WorkspacePage?
    var body: some View {
        ScrollView {
            VStack(spacing: 3) {
                ForEach(WorkspacePage.allCases) { page in
                    Button { selection = page } label: {
                        WorkspaceNavigationRow(page: page, selected: selection == page)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(selection == page ? .isSelected : [])
                }
            }
            .padding(.horizontal, 8)
            .padding(.top, 8)
        }
    }
}

struct WorkspaceCard<Content: View>: View {
    @ObservedObject private var language = AppLanguage.shared
    let title: String
    @ViewBuilder var content: Content
    init(_ title: String, @ViewBuilder content: () -> Content) { self.title = title; self.content = content() }
    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(T(title)).font(.headline).accessibilityIdentifier("workspace-card-" + title)
            content
        }.frame(maxWidth: .infinity, alignment: .leading).padding(20)
            .background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).stroke(Color.primary.opacity(0.08)))
    }
}

struct GeneralSettingsPage: View {
    @ObservedObject var store: MailStore
    var body: some View { StagedSettingsPage(store: store, draft: store.settingsDraft, page: .general) }
}
