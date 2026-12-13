using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BensonMail;

sealed partial class MainWindow
{
    static string AgentLabel => AT("小秘书", "MailAgent", "Agente de correo");
    static string AT(string zh, string en, string es) => L.Bootstrap(zh, en, es);
    readonly Grid mailAgentPage = new() { ColumnSpacing = 12 };
    readonly ListView agentConversation = new() { SelectionMode = ListViewSelectionMode.Single,
        BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock agentConversationTitle = new() { FontSize = 16,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center };
    readonly Button agentMailbox = new();
    readonly Button agentReport = new();
    Button? agentReviewButton;
    ContentDialog? agentWorkspaceDialog;
    Func<JsonElement>? agentWorkspaceFixture;
    readonly HashSet<string> selectedAgentMailboxes = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> selectedAgentReports = new(StringComparer.Ordinal);
    readonly TextBox agentQuestion = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 72 };
    readonly StackPanel agentTranscript = new() { Spacing = 10 };
    readonly ScrollViewer agentScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBlock agentStatus = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock agentFileLabel = new() { TextWrapping = TextWrapping.Wrap };
    string agentWebMode = "auto", agentWorkspaceMode = "auto", agentGenerationMode = "auto", agentMemoryMode = "auto";
    readonly TextBlock agentModeSummary = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap };
    readonly List<string> agentFiles = new();
    JsonElement agentCatalog;
    JsonElement[] agentAvailableReports = Array.Empty<JsonElement>();
    string agentId = "";
    bool changingAgentSelection;
    readonly Dictionary<string, (string question, string[] files, string partial)> agentPending = new();
    readonly Dictionary<string, string> agentChatErrors = new();
    bool creatingAgentToSend;
    MarkdownReportView? agentStream;
    Grid? agentStreamPrompt, agentStreamReply;
    string renderedAgentId = "";
    int agentVisibleMessages = ConversationPageSize;
    long agentLoadGeneration;

    void ReceiveAgentChatPartial(JsonElement ev)
    {
        var id = JsonText(ev, "agent_chat_id");
        var text = JsonText(ev, "agent_chat_partial");
        if (!agentPending.TryGetValue(id, out var pending) || pending.partial == text) return;
        agentPending[id] = (pending.question, pending.files, text);
        if (id != agentId || id != renderedAgentId || agentStream == null) return;
        var follow = NearChatEnd(agentScroll);
        agentStream.Show(text, true);
        if (follow) RestoreChatScroll(agentScroll, true, 0);
    }

    void RemoveAgentPendingView()
    {
        if (agentStreamPrompt != null) agentTranscript.Children.Remove(agentStreamPrompt);
        if (agentStreamReply != null) agentTranscript.Children.Remove(agentStreamReply);
        agentStream = null;
        agentStreamPrompt = agentStreamReply = null;
    }

    void AppendAgentPending(string id)
    {
        if (!agentPending.TryGetValue(id, out var pending)) return;
        var prompt = new MarkdownReportView { ContentSized = true, FontFamily = MailTypography.Font, FontSize = 14,
            ContentPadding = new Thickness(0) };
        prompt.Show(pending.question, true);
        var promptContent = Stack(ConversationRole(AT("你", "You", "Tú")), prompt);
        if (pending.files.Length > 0) promptContent.Children.Add(Note(string.Join(" · ", pending.files.Select(Path.GetFileName))));
        agentStream = new MarkdownReportView { ContentSized = true, FontFamily = MailTypography.Font, FontSize = 14,
            ContentPadding = new Thickness(0) };
        agentStream.Show(pending.partial, true);
        agentStreamPrompt = ConversationBubble(promptContent, true);
        agentStreamReply = ConversationBubble(Stack(ConversationRole(AgentLabel), agentStream), false);
        agentTranscript.Children.Add(agentStreamPrompt);
        agentTranscript.Children.Add(agentStreamReply);
    }

    void UpdateAgentPendingStatus() => agentStatus.Text = agentPending.ContainsKey(agentId) ?
        AT("正在等待 AI 回复…", "Waiting for AI…", "Esperando respuesta de la IA…") :
        agentChatErrors.TryGetValue(agentId, out var error) ? error : "";

    async Task<JsonElement> AgentCall(string op, params (string key, object? value)[] args)
    {
        var request = args.ToDictionary(arg => arg.key, arg => arg.value);
        request.Add("action", "mail_agent");
        request.Add("op", op);
        var result = await bridge.Call("assistant_features", request);
        if (JsonText(result, "setting") == "ui_language" && JsonText(result, "value") is var code && code != L.Code)
            await ChangeLanguage(code, persist: false);
        return result;
    }

    static IEnumerable<JsonElement> AgentItems(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var items)
            && items.ValueKind == JsonValueKind.Array ? items.EnumerateArray().ToArray() : Array.Empty<JsonElement>();

    Button AgentButton(string label, Func<Task> action)
    {
        var button = new Button { Content = label, FontFamily = MailTypography.Font };
        button.Click += async (_, _) => {
            button.IsEnabled = false;
            agentStatus.Text = "";
            try { await AgentUi(action); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }
    Button AgentIconButton(Symbol symbol, string label, Func<Task> action)
    {
        var button = AgentButton(label, action);
        button.Content = ButtonLabel(symbol, label);
        button.MinWidth = 36;
        button.MinHeight = 36;
        button.Padding = new Thickness(8);
        ToolTipService.SetToolTip(button, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    async Task AgentUi(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { agentStatus.Text = L.T(error.Message); }
    }

    MenuFlyout AgentConversationMenu(Func<string> conversationId)
    {
        var menu = new MenuFlyout();
        var copy = new MenuFlyoutItem { Text = AT("复制对话为 Markdown", "Copy conversation as Markdown", "Copiar conversación como Markdown") };
        copy.Click += async (_, _) => await AgentUi(async () => {
            var id = conversationId();
            if (id.Length == 0) return;
            var result = await AgentCall("copy_markdown", ("id", id));
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(JsonText(result, "markdown"));
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
        });
        menu.Items.Add(copy);
        var rename = new MenuFlyoutItem { Text = AT("重命名", "Rename", "Cambiar nombre") };
        rename.Click += async (_, _) => await AgentUi(async () => {
            var id = conversationId();
            if (id.Length == 0 || agentPending.ContainsKey(id)) return;
            var name = await AgentInput(AT("重命名对话", "Rename conversation", "Renombrar conversación"));
            if (name is null || agentPending.ContainsKey(id)) return;
            await AgentCall("rename", ("id", id), ("title", name));
            await RefreshAgent();
        });
        menu.Items.Add(rename);
        var delete = new MenuFlyoutItem { Text = AT("删除对话", "Delete conversation", "Eliminar conversación") };
        delete.Click += async (_, _) => await AgentUi(async () => {
            var id = conversationId();
            if (id.Length == 0 || agentPending.ContainsKey(id) ||
                !await AgentConfirm(AT("删除对话", "Delete conversation", "Eliminar conversación"), AgentConversationName(id))) return;
            if (agentPending.ContainsKey(id)) return;
            await AgentCall("delete", ("id", id));
            if (agentId == id) agentId = "";
            await RefreshAgent();
        });
        menu.Items.Add(delete);
        return menu;
    }

    string AgentConversationName(string id) => agentConversation.Items.OfType<ListViewItem>()
        .FirstOrDefault(item => item.Tag as string == id)?.Content?.ToString() ?? "";

    readonly List<Action> agentLanguageUpdates = new();
    int agentReplyReviewCount;
    Button? agentRulesButton, agentWorkspaceButton;

    void RefreshAgentLanguage()
    {
        foreach (var update in agentLanguageUpdates) update();
        RefreshAgentReferenceLabels();
        AgentUpdateModes();
        if (agentReviewButton != null)
            agentReviewButton.Content = ApprovalBadge(AT("回复审核", "Reply review", "Revisión de respuestas"), agentReplyReviewCount);
        if (agentId.Length == 0) agentConversationTitle.Text = AT("新对话", "New chat", "Nueva conversación");
        foreach (var item in agentConversation.Items.OfType<ListViewItem>()) {
            var row = item;
            row.ContextFlyout = AgentConversationMenu(() => row.Tag as string ?? "");
        }
    }

    void BuildMailAgent()
    {
        void Label(Action<string> apply, string zh, string en, string es) {
            void Update() => apply(AT(zh, en, es));
            agentLanguageUpdates.Add(Update);
            Update();
        }
        Button TextButton(string zh, string en, string es, Func<Task> action) {
            var button = AgentButton(AT(zh, en, es), action);
            Label(value => button.Content = value, zh, en, es);
            return button;
        }
        Button IconButton(Symbol symbol, string zh, string en, string es, Func<Task> action) {
            var button = AgentIconButton(symbol, AT(zh, en, es), action);
            Label(value => {
                button.Content = ButtonLabel(symbol, value);
                ToolTipService.SetToolTip(button, value);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, value);
            }, zh, en, es);
            return button;
        }
        var selectedBlue = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 95, 184));
        foreach (var key in new[] { "ListViewItemBackgroundSelected", "ListViewItemBackgroundSelectedPointerOver", "ListViewItemBackgroundSelectedPressed" })
            agentConversation.Resources[key] = selectedBlue;
        foreach (var key in new[] { "ListViewItemForegroundSelected", "ListViewItemForegroundSelectedPointerOver", "ListViewItemForegroundSelectedPressed" })
            agentConversation.Resources[key] = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
        agentMailbox.Click += async (_, _) => await AgentUi(() => PickAgentReferences(true));
        agentReport.Click += async (_, _) => await AgentUi(() => PickAgentReferences(false));
        RefreshAgentReferenceLabels();
        Label(value => agentQuestion.PlaceholderText = value, "询问邮件、起草回复或整理工作区", "Ask about mail, draft a reply, or organize the workspace", "Pregunta sobre correos, redacta una respuesta u organiza el espacio");
        agentConversation.SelectionChanged += async (_, _) => {
            if (changingAgentSelection) return;
            await AgentUi(async () => {
                if ((agentConversation.SelectedItem as ListViewItem)?.Tag is not string id) return;
                agentId = id;
                agentConversationTitle.Text = AgentConversationName(id);
                await LoadAgentConversation();
            });
        };
        var conversationPane = new Grid { RowSpacing = 8 };
        conversationPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        conversationPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var conversationHeader = new Grid { ColumnSpacing = 6 };
        conversationHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        conversationHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var chatsHeading = Heading("");
        Label(value => chatsHeading.Text = value, "对话", "Chats", "Conversaciones");
        conversationHeader.Children.Add(chatsHeading);
        var conversationCommands = Row(
            IconButton(Symbol.Refresh, "刷新", "Refresh", "Actualizar", RefreshAgent),
            IconButton(Symbol.Add, "新建对话", "New conversation", "Nueva conversación", async () => {
                agentId = JsonText(await AgentCall("create"), "id");
                await RefreshAgent();
            }));
        conversationCommands.Orientation = Orientation.Vertical;
        conversationCommands.Spacing = 6;
        conversationHeader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        conversationHeader.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(conversationCommands, 1);
        Grid.SetColumnSpan(conversationCommands, 2);
        conversationHeader.Children.Add(conversationCommands);
        conversationPane.Children.Add(conversationHeader);
        Grid.SetRow(agentConversation, 1);
        conversationPane.Children.Add(agentConversation);
        mailAgentPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(205) });
        mailAgentPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        mailAgentPage.Children.Add(conversationPane);
        var chatPane = new Grid { RowSpacing = 10, MinWidth = 420 };
        chatPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chatPane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        chatPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        chatPane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var top = new Grid { ColumnSpacing = 8 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        agentConversationTitle.Text = AT("新对话", "New chat", "Nueva conversación");
        top.Children.Add(agentConversationTitle);
        var management = Row(TextButton("记忆与指令", "Memory & instructions", "Memoria e instrucciones", ShowAgentNotes), agentReviewButton = AgentButton(AT("回复审核", "Reply review", "Revisión de respuestas"), async () => {
            await ShowAgentPendingReplies(); await RefreshAgent();
        }), agentRulesButton = TextButton("来信规则", "Incoming mail rules", "Reglas de correo entrante", ShowAgentRules),
            agentWorkspaceButton = TextButton("工作区", "Workspace", "Espacio de trabajo", ShowAgentWorkspace));
        management.Spacing = 6;
        Grid.SetColumn(management, 1);
        top.Children.Add(management);
        chatPane.Children.Add(top);
        agentScroll.Content = agentTranscript;
        var send = new Button { Content = AT("发送", "Send", "Enviar"), FontFamily = MailTypography.Font,
            Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        Label(value => send.Content = value, "发送", "Send", "Enviar");
        send.Click += async (_, _) => await AgentUi(SendAgentMessage);
        var add = new Button { Content = ButtonLabel(Symbol.Add, AT("添加", "Add", "Añadir")), MinWidth = 36, MinHeight = 36,
            Padding = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Left };
        Label(value => {
            add.Content = ButtonLabel(Symbol.Add, AT("添加", "Add", "Añadir"));
            ToolTipService.SetToolTip(add, value);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(add, value);
        }, "添加引用和选项", "Add references and options", "Añadir referencias y opciones");
        void RefreshOptions() {
            var menu = new MenuFlyout();
            void Item(string title, Action action) {
                var item = new MenuFlyoutItem { Text = title };
                item.Click += (_, _) => action(); menu.Items.Add(item);
            }
            Item(AT("选择邮箱", "Select mailboxes", "Seleccionar buzones"), () => { _ = AgentUi(() => PickAgentReferences(true)); });
            Item(AT("选择邮件", "Select messages", "Seleccionar correos"), () => { _ = AgentUi(() => PickAgentReferences(false)); });
            Item(AT("添加文件", "Attach files", "Adjuntar archivos"), () => { _ = AgentUi(async () => {
                var picker = new Windows.Storage.Pickers.FileOpenPicker();
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeFilter.Add("*");
                foreach (var file in await picker.PickMultipleFilesAsync())
                    if (!agentFiles.Contains(file.Path)) agentFiles.Add(file.Path);
                AgentUpdateFiles();
            }); });
            Item(AT("清除附件", "Clear attachments", "Quitar adjuntos"), () => { agentFiles.Clear(); AgentUpdateFiles(); });
            void Mode(string label, Action<string> set) {
                var sub = new MenuFlyoutSubItem { Text = label };
                foreach (var (value, title) in new[] { ("auto", AT("未指定", "Automatic", "Automático")), ("require", AT("必须", "Require", "Obligatorio")), ("forbid", AT("禁止", "Forbid", "Prohibido")) }) {
                    var option = new MenuFlyoutItem { Text = title };
                    option.Click += (_, _) => { set(value); AgentUpdateModes(); }; sub.Items.Add(option);
                }
                menu.Items.Add(sub);
            }
            Mode(AT("联网搜索", "Web search", "Búsqueda web"), v => agentWebMode = v);
            Mode(AT("引用工作区", "Reference workspace", "Espacio de trabajo"), v => agentWorkspaceMode = v);
            Mode(AT("生成文件", "Generate files", "Generar archivos"), v => agentGenerationMode = v);
            Mode(AT("更新记忆", "Update memory", "Actualizar memoria"), v => agentMemoryMode = v);
            add.Flyout = menu;
        }
        agentLanguageUpdates.Add(RefreshOptions);
        RefreshOptions();
        var actions = new Grid();
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actions.Children.Add(add);
        Grid.SetColumn(send, 1); actions.Children.Add(send);
        var content = new FrameworkElement[] { top, agentScroll,
            Stack(agentModeSummary, agentFileLabel, agentQuestion, actions), agentStatus };
        for (var row = 1; row < content.Length; row++) {
            Grid.SetRow(content[row], row); chatPane.Children.Add(content[row]);
        }
        Grid.SetColumn(chatPane, 1);
        mailAgentPage.Children.Add(chatPane);
        agentQuestion.AddHandler(UIElement.KeyDownEvent, new Microsoft.UI.Xaml.Input.KeyEventHandler(async (_, e) => {
            if (!chatEnterToSendSetting.IsOn || e.Key != Windows.System.VirtualKey.Enter
                || Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
            e.Handled = true;
            await AgentUi(SendAgentMessage);
        }), true);
    }

    void AgentUpdateModes() {
        var parts = new[] { (agentWebMode, AT("联网搜索", "web search", "búsqueda web")),
            (agentWorkspaceMode, AT("引用工作区", "workspace", "espacio de trabajo")),
            (agentGenerationMode, AT("生成文件", "file generation", "generación de archivos")),
            (agentMemoryMode, AT("更新记忆", "update memory", "actualizar memoria")) }
            .Where(x => x.Item1 != "auto").Select(x => (x.Item1 == "require" ? AT("必须", "Require: ", "Obligatorio: ") : AT("禁止", "Forbid: ", "Prohibido: ")) + x.Item2).ToList();
        if (selectedAgentMailboxes.Count > 0) parts.Add(AT("邮箱", "Mailboxes", "Buzones") + $" {selectedAgentMailboxes.Count}");
        if (selectedAgentReports.Count > 0) parts.Add(AT("邮件", "Messages", "Correos") + $" {selectedAgentReports.Count}");
        agentModeSummary.Text = parts.Count == 0 ? "" : AT("已指定小秘书：", "Selected for MailAgent: ", "Seleccionado: ") + string.Join("、", parts);
        agentModeSummary.Visibility = parts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void AgentUpdateFiles() => agentFileLabel.Text = string.Join(" · ", agentFiles.Select(path => Path.GetFileName(path)));
    async Task RefreshAgent()
    {
        agentCatalog = await AgentCall("list");
        UpdateAgentReplyBadge(agentCatalog);
        var conversations = AgentItems(agentCatalog, "conversations").ToArray();
        changingAgentSelection = true;
        try {
            agentConversation.Items.Clear();
            foreach (var conversation in conversations) {
                var id = JsonText(conversation, "id");
                agentConversation.Items.Add(new ListViewItem {
                    Tag = id, Content = JsonText(conversation, "title"), ContextFlyout = AgentConversationMenu(() => id)
                });
            }
            var index = Array.FindIndex(conversations, conversation => JsonText(conversation, "id") == agentId);
            agentConversation.SelectedIndex = index >= 0 ? index : conversations.Length > 0 ? 0 : -1;
            agentId = agentConversation.SelectedIndex >= 0 ? JsonText(conversations[agentConversation.SelectedIndex], "id") : "";
            agentConversationTitle.Text = agentId.Length > 0 ? AgentConversationName(agentId) : AT("新对话", "New chat", "Nueva conversación");
            selectedAgentMailboxes.IntersectWith(AgentItems(agentCatalog, "mailboxes").Select(item => item.ToString()));
            RefreshAgentReports();
        }
        finally { changingAgentSelection = false; }
        await LoadAgentConversation();
    }

    void RefreshAgentReferenceLabels()
    {
        AgentUpdateModes();
        agentMailbox.Content = AT("选择邮箱", "Select mailboxes", "Seleccionar buzones") + $" ({selectedAgentMailboxes.Count})";
        agentReport.Content = AT("选择邮件", "Select messages", "Seleccionar correos") + $" ({selectedAgentReports.Count})";
    }

    void RefreshAgentReports()
    {
        agentAvailableReports = AgentItems(agentCatalog, "reports").Where(report =>
            selectedAgentMailboxes.Count == 0 || selectedAgentMailboxes.Contains(JsonText(report, "mailbox"))).ToArray();
        selectedAgentReports.IntersectWith(agentAvailableReports.Select(report => JsonText(report, "path")));
        RefreshAgentReferenceLabels();
    }

    async Task PickAgentReferences(bool mailbox)
    {
        var selected = mailbox ? selectedAgentMailboxes : selectedAgentReports;
        var rows = mailbox ? AgentItems(agentCatalog, "mailboxes").Select(item => (item.ToString(), item.ToString())).ToArray()
            : agentAvailableReports.Select(item => (JsonText(item, "path"), JsonText(item, "title") + " · " + JsonText(item, "mailbox"))).ToArray();
        var draft = new HashSet<string>(selected, selected.Comparer);
        var limit = mailbox ? 50 : 20;
        var filter = new TextBox { PlaceholderText = AT("搜索列表", "Filter list", "Filtrar lista") };
        var list = new StackPanel { Spacing = 4 };
        var count = new TextBlock();
        var checks = new List<(string Key, CheckBox Box)>();
        void UpdateChecks() {
            count.Text = $"{draft.Count} / {limit}";
            foreach (var (key, box) in checks) box.IsEnabled = draft.Count < limit || draft.Contains(key);
        }
        void Render() {
            list.Children.Clear(); checks.Clear();
            foreach (var (key, label) in rows.Where(row => row.Item2.Contains(filter.Text, StringComparison.OrdinalIgnoreCase))) {
                var box = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = draft.Contains(key) };
                box.Checked += (_, _) => { draft.Add(key); UpdateChecks(); };
                box.Unchecked += (_, _) => { draft.Remove(key); UpdateChecks(); };
                checks.Add((key, box)); list.Children.Add(box);
            }
            UpdateChecks();
        }
        filter.TextChanged += (_, _) => Render();
        var clear = new Button { Content = AT("清空", "Clear", "Borrar") };
        clear.Click += (_, _) => { draft.Clear(); Render(); };
        Render();
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot,
            Title = mailbox ? AT("选择邮箱", "Select mailboxes", "Seleccionar buzones") : AT("选择邮件", "Select messages", "Seleccionar correos"),
            Content = Stack(filter, new ScrollViewer { Content = list, MaxHeight = 360, MinHeight = 150 }, Row(clear, count)),
            PrimaryButtonText = AT("确认", "Confirm", "Confirmar"), CloseButtonText = AT("取消", "Cancel", "Cancelar") };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        selected.Clear(); selected.UnionWith(draft);
        RefreshAgentReports();
    }

    async Task LoadAgentConversation(int? earlierLimit = null)
    {
        var generation = ++agentLoadGeneration;
        var id = agentId;
        UpdateAgentPendingStatus();
        if (id != renderedAgentId || id.Length == 0) {
            agentVisibleMessages = ConversationPageSize;
            RemoveAgentPendingView();
            agentTranscript.Children.Clear();
            renderedAgentId = id;
            AppendAgentPending(id);
            RestoreChatScroll(agentScroll, true, 0);
        }
        if (id.Length == 0) return;
        if (earlierLimit.HasValue) agentChatErrors.Remove(id);
        try {
            var result = await AgentCall("history", ("id", id), ("limit", earlierLimit ?? agentVisibleMessages));
            if (exitRequested || id != agentId || generation != agentLoadGeneration) return;
            if (earlierLimit is int visible) agentVisibleMessages = visible;
            RenderAgentConversation(result, id, revealEarlier: earlierLimit.HasValue);
            UpdateAgentPendingStatus();
        } catch (Exception error) {
            if (exitRequested || id != agentId || generation != agentLoadGeneration) return;
            agentChatErrors[id] = L.T(error.Message);
            UpdateAgentPendingStatus();
        }
    }

    string SelectedAgentReport() => selectedAgentReports.Count == 1 ? selectedAgentReports.First() : "";

    async Task SendAgentMessage()
    {
        var question = agentQuestion.Text.Trim();
        if (creatingAgentToSend || agentPending.ContainsKey(agentId) || (question.Length == 0 && agentFiles.Count == 0)) return;
        var id = agentId;
        var files = agentFiles.ToArray();
        var mailboxes = selectedAgentMailboxes.ToArray();
        var reports = selectedAgentReports.ToArray();
        var (web, workspace, generation, memory) = (agentWebMode, agentWorkspaceMode, agentGenerationMode, agentMemoryMode);
        if (id.Length == 0) {
            creatingAgentToSend = true;
            try {
                id = JsonText(await AgentCall("create"), "id");
                if (agentId.Length == 0) agentId = id;
            }
            finally { creatingAgentToSend = false; }
        }
        agentChatErrors.Remove(id);
        agentPending[id] = (question, files, "");
        if (id == agentId) {
            if (agentQuestion.Text.Trim() == question) agentQuestion.Text = "";
            agentFiles.RemoveAll(path => files.Contains(path)); AgentUpdateFiles();
            if (renderedAgentId == id) {
                RemoveAgentPendingView();
                AppendAgentPending(id);
                RestoreChatScroll(agentScroll, true, 0);
            }
            UpdateAgentPendingStatus();
        }
        try {
            var limit = id == renderedAgentId ? agentVisibleMessages : ConversationPageSize;
            var send = AgentCall("send", ("id", id), ("text", question), ("files", files),
                ("mailboxes", mailboxes), ("reports", reports), ("web_mode", web),
                ("workspace_mode", workspace), ("generation_mode", generation), ("memory_mode", memory), ("limit", limit));
            if (agentConversation.Items.Count == 0 && id == agentId) {
                _ = AgentUi(RefreshAgent);
            }
            var result = await send;
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("reports_changed", out var changed)
                && changed.ValueKind == JsonValueKind.True) await Refresh();
            agentPending.Remove(id);
            var title = JsonText(result, "title");
            if (title.Length > 0) {
                foreach (var item in agentConversation.Items.OfType<ListViewItem>())
                    if (item.Tag as string == id) { item.Content = title; break; }
                if (id == agentId) agentConversationTitle.Text = title;
            }
            if (id == agentId) {
                ++agentLoadGeneration;
                RenderAgentConversation(result, id);
                if (limit < agentVisibleMessages && ApprovalCount(result, "message_count") > limit)
                    await LoadAgentConversation();
            }
        }
        catch (Exception error) {
            agentChatErrors[id] = L.T(error.Message);
            if (id == agentId && agentQuestion.Text.Length == 0 && agentFiles.Count == 0) {
                agentQuestion.Text = question;
                agentFiles.AddRange(files); AgentUpdateFiles();
            }
        }
        finally {
            if (agentPending.Remove(id) && id == renderedAgentId) RemoveAgentPendingView();
            UpdateAgentPendingStatus();
        }
        UpdateAgentReplyBadge(await AgentCall("list"));
    }

    static Grid ApprovalBadge(string label, int count)
    {
        var grid = new Grid();
        grid.Children.Add(new TextBlock { Text = label });
        if (count > 0) grid.Children.Add(new Border {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Firebrick),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(5, 0, 5, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -10, -12, 0), IsHitTestVisible = false,
            Child = new TextBlock { Text = count.ToString(), FontSize = 10,
                Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White) }
        });
        return grid;
    }
    static int ApprovalCount(JsonElement result, string key) => result.ValueKind == JsonValueKind.Object &&
        result.TryGetProperty(key, out var value) && value.TryGetInt32(out var count) ? count : 0;
    void UpdateAgentReplyBadge(JsonElement result)
    {
        agentReplyReviewCount = ApprovalCount(result, "reply_review_count");
        if (agentReviewButton != null) agentReviewButton.Content = ApprovalBadge(
            AT("回复审核", "Reply review", "Revisión de respuestas"), ApprovalCount(result, "reply_review_count"));
    }

    void RenderAgentConversation(JsonElement result, string id, bool revealEarlier = false)
    {
        var offset = agentScroll.VerticalOffset;
        var follow = id != renderedAgentId || NearChatEnd(agentScroll);
        RemoveAgentPendingView();
        agentTranscript.Children.Clear();
        if (renderedAgentId != id) agentVisibleMessages = ConversationPageSize;
        renderedAgentId = id;
        if (result.TryGetProperty("compressed", out var compressed) && compressed.ValueKind == JsonValueKind.True)
            agentTranscript.Children.Add(Note(AT("较早的上下文已压缩。完整聊天记录仍保存在本机。", "Earlier context was compacted. Full history remains on this device.", "Se resumió el contexto anterior. El historial completo sigue en este dispositivo.")));
        var messages = AgentItems(result, "messages").ToArray();
        var messageCount = result.TryGetProperty("message_count", out var count) && count.TryGetInt32(out var total)
            ? total : messages.Length;
        if (messages.Length > agentVisibleMessages || messageCount > messages.Length)
            agentTranscript.Children.Add(EarlierMessages(async () => {
                if (exitRequested || id != agentId || id != renderedAgentId) return;
                var limit = agentVisibleMessages + ConversationPageSize;
                if (messages.Length < limit && messageCount > messages.Length) {
                    await LoadAgentConversation(limit);
                } else {
                    agentVisibleMessages = limit;
                    RenderAgentConversation(result, id, revealEarlier: true);
                }
            }));
        foreach (var message in messages.TakeLast(agentVisibleMessages)) {
            var isUser = JsonText(message, "role") == "user";
            var role = isUser ? AT("你", "You", "Tú") : AgentLabel;
            var body = JsonText(message, "content");
            if (body.Length == 0) body = JsonText(message, "text");
            var fileNames = AgentItems(message, "files").Select(file => JsonText(file, "name")).ToArray();
            var content = new MarkdownReportView { ContentSized = true, FontFamily = MailTypography.Font, FontSize = 14,
                ContentPadding = new Thickness(0) };
            content.Show(body, true);
            var card = Stack(ConversationRole(role), content);
            if (fileNames.Length > 0) card.Children.Add(Note(string.Join(" · ", fileNames)));
            agentTranscript.Children.Add(ConversationBubble(card, isUser));
        }
        if (result.TryGetProperty("proposal", out var proposal) && proposal.ValueKind == JsonValueKind.Object) {
            var header = JsonText(proposal, "kind") switch {
                "trash" => AT("移至垃圾箱", "Move to Trash", "Mover a la papelera"),
                "report_trash" => AT("将本地报告移到回收站", "Move local reports to Recycle Bin", "Mover los informes locales a la papelera"),
                "workspace_save" => AT("保存到工作区", "Save to workspace", "Guardar en el espacio de trabajo"),
                "workspace_generate" => AT("生成文件", "Generate file", "Generar archivo"),
                "workspace_edit" => AT("编辑文件", "Edit file", "Editar archivo"),
                "workspace_create" => AT("新建文件夹", "Create folder", "Crear carpeta"),
                "workspace_rename" => AT("移动或重命名", "Move or rename", "Mover o renombrar"),
                "workspace_delete" => AT("删除工作区项目", "Delete workspace item", "Eliminar elemento"),
                "incoming_rule" => AT("修改来信规则", "Update incoming rules", "Actualizar reglas de correo"),
                "app_setting" => AT("修改设置", "Update setting", "Actualizar configuración"),
                "report_grouping" => AT("调整报告树", "Reorganize report tree", "Reorganizar informes"),
                _ => ""
            };
            var details = new[] {
                (AT("邮箱", "Mailbox", "Buzón"), "mailbox"),
                (AT("发件人", "Sender", "Remitente"), "sender"),
                (AT("收件人", "Recipient", "Destinatario"), "recipient"),
                (AT("主题", "Subject", "Asunto"), "subject"),
                (AT("原位置", "Source", "Origen"), "path"),
                (AT("待保存文件", "Files to save", "Archivos que se guardarán"), "source_names"),
                (AT("新位置", "Destination", "Destino"), "destination"),
                (AT("正文", "Body", "Mensaje"), "body"),
                (AT("修改前后", "Before and after", "Antes y después"), "changes"),
                (AT("分组", "Grouping", "Agrupación"), "grouping")
            };
            var lines = details.Select(pair => (pair.Item1, JsonText(proposal, pair.Item2)))
                .Where(pair => pair.Item2.Length > 0).Select(pair => $"{pair.Item1}: {pair.Item2}");
            var targets = AgentItems(proposal, "targets").Select((target, index) =>
                $"{index + 1}. " + string.Join("\n", new[] { "subject", "sender", "mailbox", "folder", "path" }
                    .Select(key => JsonText(target, key)).Where(value => value.Length > 0)));
            var preview = string.Join("\n\n", lines.Concat(targets));
            if (header.Length > 0) {
                var accept = AgentButton(AT("确认执行", "Confirm action", "Confirmar acción"), async () => {
                    if (!await AgentConfirm(header, preview)) return;
                    var limit = id == renderedAgentId ? agentVisibleMessages : ConversationPageSize;
                    var applied = await AgentCall("confirm", ("id", id), ("proposal_id", JsonText(proposal, "id")),
                        ("confirmed", true), ("limit", limit));
                    if (id == agentId) {
                        ++agentLoadGeneration;
                        RenderAgentConversation(applied, id);
                        if (limit < agentVisibleMessages && ApprovalCount(applied, "message_count") > limit)
                            await LoadAgentConversation();
                    }
                    if (applied.ValueKind == JsonValueKind.Object && applied.TryGetProperty("reports_changed", out var changed)
                        && changed.ValueKind == JsonValueKind.True) await Refresh();
                    if (JsonText(proposal, "kind") == "report_grouping") {
                        SetReportGrouping(applied);
                        reportTree.IsChecked = AgentItems(applied, "levels").Any();
                        await bridge.Call("report_view", new { report_tree = reportTree.IsChecked == true });
                        await Refresh();
                    }
                });
                accept.Content = ApprovalBadge(AT("查看待确认操作", "Review pending action", "Revisar acción pendiente"),
                    ApprovalCount(result, "pending_action_count"));
                agentTranscript.Children.Add(accept);
            }
        }
        AppendAgentPending(id);
        RestoreChatScroll(agentScroll, !revealEarlier && follow, revealEarlier ? 0 : offset);
    }

    void SetReportGrouping(JsonElement view)
    {
        var levels = AgentItems(view, "levels").Select(level => level.GetString())
            .Where(level => level is "mailbox" or "date" or "sender").Distinct().ToArray();
        reportGrouping = levels.Length == 0 ? DefaultReportGrouping : levels.Cast<string>().ToArray();
        reportTreePath.Clear();
    }

    async Task<string?> AgentInput(string title, string initial = "")
    {
        var field = new TextBox { Text = initial };
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = title, Content = field,
            PrimaryButtonText = AT("保存", "Save", "Guardar"), CloseButtonText = AT("取消", "Cancel", "Cancelar") };
        return await dialog.ShowAsync() == ContentDialogResult.Primary && field.Text.Trim().Length > 0 ? field.Text.Trim() : null;
    }

    async Task<bool> AgentConfirm(string title, string message)
    {
        var content = new ScrollViewer { MaxHeight = 410, Content = new TextBlock {
            Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
        } };
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = title, Content = content,
            PrimaryButtonText = AT("确认", "Confirm", "Confirmar"), CloseButtonText = AT("取消", "Cancel", "Cancelar"),
            DefaultButton = ContentDialogButton.Close };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    async Task ShowAgentWorkspace()
    {
        var folderPath = "";
        var basePath = "";
        var rootLabel = Note("");
        var directoryLabel = Note("/");
        var retainedLabel = Note("");
        retainedLabel.Visibility = Visibility.Collapsed;
        var entries = new ListView { SelectionMode = ListViewSelectionMode.Single, MinHeight = 250 };
        Button up = null!;
        up = AgentIconButton(Symbol.Up, AT("上一级", "Go up", "Subir"), async () => {
            folderPath = Path.GetDirectoryName(folderPath)?.Replace('\\', '/') ?? "";
            await Load();
        });
        string Relative(string name) => folderPath.Length == 0 ? name : folderPath + "/" + name;

        async Task ApplyResult(JsonElement result) {
            basePath = JsonText(result, "root", JsonText(result, "path"));
            rootLabel.Text = basePath;
            directoryLabel.Text = folderPath.Length == 0 ? "/" : folderPath;
            up.IsEnabled = folderPath.Length > 0;
            entries.Items.Clear();
            foreach (var item in AgentItems(result, "entries")) {
                var path = JsonText(item, "path");
                var parent = Path.GetDirectoryName(path.Replace('/', Path.DirectorySeparatorChar)) ?? "";
                if (!string.Equals(parent, folderPath.Replace('/', Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) continue;
                var isDirectory = item.TryGetProperty("is_dir", out var kind) && kind.ValueKind == JsonValueKind.True;
                var row = Row(new TextBlock {
                        Text = isDirectory ? "📁" : "📄",
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Segoe UI Emoji"),
                        FontSize = 16, Width = 22
                    },
                    new TextBlock { Text = JsonText(item, "name"), VerticalAlignment = VerticalAlignment.Center });
                row.Spacing = 10;
                var menu = new MenuFlyout();
                var rename = new MenuFlyoutItem { Text = AT("重命名", "Rename", "Renombrar") };
                rename.Click += async (_, _) => {
                    var value = await AgentInput(AT("重命名", "Rename", "Renombrar"), Path.GetFileName(path));
                    if (value != null) {
                        await AgentCall("workspace_rename", ("path", path), ("destination", Relative(value)));
                        await Load();
                    }
                };
                menu.Items.Add(rename);
                var delete = new MenuFlyoutItem { Text = AT("删除", "Delete", "Eliminar") };
                delete.Click += async (_, _) => {
                    if (await AgentConfirm(AT("删除所选工作区项目？", "Delete the selected workspace item?", "¿Eliminar el elemento seleccionado?"), path)) {
                        await AgentCall("workspace_delete", ("path", path), ("confirmed", true));
                        await Load();
                    }
                };
                menu.Items.Add(delete);
                var listItem = new ListViewItem { Tag = path, Content = row, ContextFlyout = menu,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                listItem.DoubleTapped += async (_, _) => {
                    if (isDirectory) {
                        folderPath = path;
                        await Load();
                    } else if (basePath.Length > 0) {
                        var full = Path.Combine(basePath, path.Replace('/', Path.DirectorySeparatorChar));
                        Open(Path.GetDirectoryName(full) ?? basePath);
                    }
                };
                entries.Items.Add(listItem);
            }
        }
        async Task Load() {
            var result = agentWorkspaceFixture != null ? agentWorkspaceFixture() : await AgentCall("workspace", ("path", folderPath));
            await ApplyResult(result);
        }
        void RememberRetained(JsonElement result) {
            var files = AgentItems(result, "retained").Select(item => item.ToString()).Where(value => value.Length > 0).ToArray();
            retainedLabel.Text = files.Length == 0 ? "" :
                AT("这些文件仍保留在旧位置", "These files remain at the previous location", "Estos archivos siguen en la ubicación anterior") +
                "\n" + string.Join("\n", files.Take(5));
            retainedLabel.Visibility = files.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        async Task Mutate(string op, params (string key, object? value)[] args) {
            var result = await AgentCall(op, args);
            RememberRetained(result);
            await Load();
        }

        var change = AgentButton(AT("更改位置", "Change location", "Cambiar ubicación"), async () => {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var destination = await picker.PickSingleFolderAsync();
            if (destination != null && await AgentConfirm(
                AT("将工作区文件迁移到选定位置？", "Move workspace files to the chosen location?", "¿Mover los archivos a la ubicación seleccionada?"),
                destination.Path)) {
                var result = await AgentCall("workspace_migrate", ("destination", destination.Path));
                RememberRetained(result);
                folderPath = ""; await Load();
            }
        });
        var newFolder = AgentButton(AT("新建文件夹", "New folder", "Nueva carpeta"), async () => {
            var name = await AgentInput(AT("新建文件夹", "New folder", "Nueva carpeta"));
            if (name != null) await Mutate("workspace_create", ("path", Relative(name)));
        });
        var import = AgentButton(AT("导入文件", "Import files", "Importar archivos"), async () => {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var picked = await picker.PickMultipleFilesAsync();
            if (picked.Count > 0) await Mutate("workspace_import", ("path", folderPath), ("files", picked.Select(item => item.Path).ToArray()));
        });
        var storeButton = new Button { Content = AT("存入选中的邮件", "Store selected message", "Guardar correo seleccionado") };
        var storeMenu = new MenuFlyout();
        foreach (var (kind, label) in new[] { ("report", AT("报告", "Report", "Informe")), ("original", AT("原文", "Original", "Original")) }) {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += async (_, _) => {
                var report = SelectedAgentReport();
                if (report.Length > 0) await Mutate("workspace_store", ("path", folderPath), ("report", report), ("kind", kind));
                else agentStatus.Text = AT("请先在聊天页选择一封邮件。", "Select an email in the chat first.", "Elige un correo en el chat.");
            };
            storeMenu.Items.Add(item);
        }
        storeButton.Flyout = storeMenu;

        var toolbar = new Grid { ColumnSpacing = 8 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.Children.Add(up);
        directoryLabel.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(directoryLabel, 1); toolbar.Children.Add(directoryLabel);
        Grid.SetColumn(newFolder, 2); toolbar.Children.Add(newFolder);
        Grid.SetColumn(import, 3); toolbar.Children.Add(import);
        Grid.SetColumn(storeButton, 4); toolbar.Children.Add(storeButton);
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(Heading(AT("工作区", "Workspace", "Espacio de trabajo")));
        Grid.SetColumn(change, 1); header.Children.Add(change);
        var content = new Grid { Width = 760, Height = 500, RowSpacing = 10 };
        for (var row = 0; row < 6; row++) content.RowDefinitions.Add(new RowDefinition {
            Height = row == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto
        });
        content.Children.Add(header);
        Grid.SetRow(rootLabel, 1); content.Children.Add(rootLabel);
        Grid.SetRow(toolbar, 2); content.Children.Add(toolbar);
        Grid.SetRow(entries, 3); content.Children.Add(entries);
        Grid.SetRow(retainedLabel, 4); content.Children.Add(retainedLabel);
        var footerText = new TextBlock { Text = AT("双击文件夹进入，双击文件在资源管理器中定位。", "Double-click a folder to open it, or a file to locate it in File Explorer.", "Haz doble clic en una carpeta para abrirla o en un archivo para localizarlo en el Explorador."),
            TextWrapping = TextWrapping.Wrap, Opacity = .7 };
        var footer = new Grid { ColumnSpacing = 12 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(footerText);
        var close = new Button { Content = AT("关闭", "Close", "Cerrar"), MinWidth = 96 };
        Grid.SetColumn(close, 1); footer.Children.Add(close);
        Grid.SetRow(footer, 5); content.Children.Add(footer);
        ContentDialog dialog = null!;
        dialog = agentWorkspaceDialog = new ContentDialog { XamlRoot = layout.XamlRoot, Content = content };
        close.Click += (_, _) => dialog.Hide();
        dialog.Resources["ContentDialogMaxWidth"] = 840.0;
        dialog.Resources["ContentDialogMinWidth"] = 800.0;
        try {
            await Load();
            await dialog.ShowAsync();
        } finally {
            agentWorkspaceDialog = null;
        }
    }
}
