using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BensonMail;

sealed partial class MainWindow
{
    sealed record ReplyReviewEdit(string Recipient, string Subject, string Body, string[] Files, bool HasEml = false)
    {
        public bool Valid => !string.IsNullOrWhiteSpace(Recipient) && !string.IsNullOrWhiteSpace(Subject) &&
            (!string.IsNullOrWhiteSpace(Body) || HasEml);
        public bool Matches(ReplyReviewEdit other) => Recipient == other.Recipient && Subject == other.Subject &&
            Body == other.Body && Files.SequenceEqual(other.Files) && HasEml == other.HasEml;
        public object Payload => new { recipient = Recipient, subject = Subject, body = Body, attachments = Files };

        public static ReplyReviewEdit From(JsonElement row) => new(JsonText(row, "recipient"),
            JsonText(row, "subject"), JsonText(row, "body", JsonText(row, "draft")),
            AgentItems(row, "attachments").Where(file => file.ValueKind == JsonValueKind.String)
                .Select(file => file.GetString()!).ToArray(), !string.IsNullOrWhiteSpace(JsonText(row, "eml_template")));
    }

    async Task ShowAgentPendingReplies(bool showAutomationLog = false,
        Func<string, JsonElement>? fixture = null, Action<ContentDialog>? present = null)
    {
        var root = layout.XamlRoot;
        var dialog = new ContentDialog { XamlRoot = root };
        AutomationProperties.SetName(dialog, AT("回复审核", "Reply review", "Revisión de respuestas"));
        dialog.Resources["ContentDialogMaxWidth"] = 800d;
        var panel = new Grid { RowSpacing = 12 };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        dialog.Content = panel;

        var draftsButton = new Button { Content = AT("待审核回复", "Replies to review", "Respuestas pendientes") };
        var journalButton = new Button { Content = AT("自动操作记录", "Automation log", "Registro de automatización") };
        draftsButton.HorizontalAlignment = journalButton.HorizontalAlignment = HorizontalAlignment.Stretch;
        var tabs = new Grid { ColumnSpacing = 4 };
        for (var index = 0; index < 2; index++)
            tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tabs.Children.Add(draftsButton);
        Grid.SetColumn(journalButton, 1);
        tabs.Children.Add(journalButton);
        panel.Children.Add(tabs);

        var entries = new ListView { SelectionMode = ListViewSelectionMode.Single, IsTabStop = true };
        var journal = new ListView { SelectionMode = ListViewSelectionMode.None };
        AutomationProperties.SetAutomationId(entries, "ReplyReviewDrafts");
        AutomationProperties.SetAutomationId(journal, "ReplyReviewJournal");
        var editor = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch };
        AutomationProperties.SetAutomationId(editor, "ReplyReviewEditor");
        var split = new Grid { ColumnSpacing = 8 };
        var draftColumn = new ColumnDefinition();
        split.ColumnDefinitions.Add(draftColumn);
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        split.Children.Add(entries);
        var divider = new Border { Width = 1, Background = new SolidColorBrush(Microsoft.UI.Colors.Gray), Opacity = .25 };
        Grid.SetColumn(divider, 1);
        split.Children.Add(divider);
        Grid.SetColumn(editor, 2);
        split.Children.Add(editor);
        var emptyDrafts = Stack(new SymbolIcon(Symbol.Mail) { HorizontalAlignment = HorizontalAlignment.Center },
            Note(AT("没有待审核的回复", "No replies to review", "No hay respuestas pendientes")));
        emptyDrafts.HorizontalAlignment = HorizontalAlignment.Center;
        emptyDrafts.VerticalAlignment = VerticalAlignment.Center;
        var emptyJournal = Note(AT("暂无执行记录", "No automation activity", "Aún no hay actividad"));
        emptyJournal.HorizontalAlignment = HorizontalAlignment.Center;
        emptyJournal.VerticalAlignment = VerticalAlignment.Center;
        var body = new Grid();
        body.Children.Add(split);
        body.Children.Add(journal);
        body.Children.Add(emptyDrafts);
        body.Children.Add(emptyJournal);
        Grid.SetRow(body, 1);
        panel.Children.Add(body);

        var refresh = new Button { Content = AT("刷新", "Refresh", "Actualizar") };
        var close = new Button { Content = AT("关闭", "Close", "Cerrar") };
        var progress = new ConversationBusyIndicator();
        var status = Note("");
        status.IsTextSelectionEnabled = true;
        var footer = new Grid { ColumnSpacing = 10 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(Row(progress, refresh));
        Grid.SetColumn(status, 1);
        footer.Children.Add(status);
        Grid.SetColumn(close, 2);
        footer.Children.Add(close);
        Grid.SetRow(footer, 2);
        panel.Children.Add(footer);

        var drafts = Array.Empty<JsonElement>();
        var edits = new Dictionary<string, ReplyReviewEdit>();
        var selected = "";
        var showingJournal = showAutomationLog;
        var busy = false;
        var updatingEntries = false;
        var draftsLoaded = false;
        var journalLoaded = false;

        void ResizeDialog()
        {
            panel.Width = Math.Clamp(root.Size.Width - 90, 380, 724);
            panel.Height = Math.Clamp(root.Size.Height - 100, 290, 444);
            draftColumn.Width = new GridLength(Math.Clamp(panel.Width * .31, 120, 224));
        }
        void RootChanged(XamlRoot _, XamlRootChangedEventArgs __) => ResizeDialog();
        void RefreshTab()
        {
            var accent = (Style)Application.Current.Resources["AccentButtonStyle"];
            draftsButton.Style = showingJournal ? null : accent;
            journalButton.Style = showingJournal ? accent : null;
            split.Visibility = !showingJournal && drafts.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            journal.Visibility = showingJournal && journal.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            emptyDrafts.Visibility = !showingJournal && draftsLoaded && drafts.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            emptyJournal.Visibility = showingJournal && journalLoaded && journal.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        async Task Run(Func<Task> operation)
        {
            if (busy) return;
            busy = progress.IsActive = true;
                progress.IsActive = true;
            draftsButton.IsEnabled = journalButton.IsEnabled = entries.IsEnabled = editor.IsEnabled = refresh.IsEnabled = close.IsEnabled = false;
            status.Text = "";
            try { await operation(); }
            catch (Exception error) { status.Text = L.T(error.Message); PresentError(error.Message); }
            finally {
                busy = false;
                progress.IsActive = false;
                draftsButton.IsEnabled = journalButton.IsEnabled = entries.IsEnabled = editor.IsEnabled = refresh.IsEnabled = close.IsEnabled = true;
            }
        }

        static ListViewItem ReviewRow(string title, string detail, bool selectableText = false)
        {
            var heading = new TextBlock { Text = title, FontFamily = MailTypography.Font,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = selectableText };
            var caption = Note(detail);
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            caption.MaxLines = 2;
            caption.IsTextSelectionEnabled = selectableText;
            return new ListViewItem { HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(9, 6, 9, 6),
                Content = new StackPanel { Spacing = 4, Children = { heading, caption } } };
        }

        void RenderDrafts()
        {
            updatingEntries = true;
            entries.Items.Clear();
            foreach (var draft in drafts) {
                var item = ReviewRow(JsonText(draft, "subject"), JsonText(draft, "recipient"));
                item.Tag = JsonText(draft, "id");
                entries.Items.Add(item);
            }
            var selection = Array.FindIndex(drafts, draft => JsonText(draft, "id") == selected);
            entries.SelectedIndex = selection < 0 && drafts.Length > 0 ? 0 : selection;
            updatingEntries = false;
            ShowDraft();
        }

        async Task LoadCurrent()
        {
            var operation = showingJournal ? "rules_log" : "rules_pending";
            var snapshot = fixture != null ? fixture(operation) : await AgentCall(operation);
            if (showingJournal) {
                journal.Items.Clear();
                foreach (var row in AgentItems(snapshot, "entries")) {
                    var detail = string.Join(" · ", new[] { "time", "mailbox", "action", "status" }
                        .Select(key => JsonText(row, key)).Where(value => value.Length > 0));
                    journal.Items.Add(ReviewRow(JsonText(row, "subject"), detail, selectableText: true));
                }
                journalLoaded = true;
            } else {
                drafts = AgentItems(snapshot, "drafts").ToArray();
                draftsLoaded = true;
                RenderDrafts();
            }
            RefreshTab();
        }

        void ShowDraft()
        {
            var index = entries.SelectedIndex;
            if (index < 0 || index >= drafts.Length) {
                selected = "";
                editor.Content = null;
                return;
            }
            var draft = drafts[index];
            var id = selected = JsonText(draft, "id");
            var original = ReplyReviewEdit.From(draft);
            var current = edits.GetValueOrDefault(id) ?? original;
            var recipient = new TextBox { Text = current.Recipient, FontFamily = MailTypography.Font,
                PlaceholderText = AT("收件人", "Recipient", "Destinatario") };
            var subject = new TextBox { Text = current.Subject, FontFamily = MailTypography.Font,
                PlaceholderText = AT("主题", "Subject", "Asunto") };
            var message = new TextBox { Text = current.Body, FontFamily = MailTypography.Font,
                TextWrapping = TextWrapping.Wrap, AcceptsReturn = true };
            AutomationProperties.SetName(recipient, recipient.PlaceholderText);
            AutomationProperties.SetName(subject, subject.PlaceholderText);
            AutomationProperties.SetName(message, AT("正文", "Message body", "Cuerpo del mensaje"));
            var files = current.Files.ToList();
            var discard = new Button { Content = AT("丢弃草稿", "Discard draft", "Descartar borrador") };
            var save = new Button { Content = AT("保存草稿", "Save draft", "Guardar borrador") };
            var send = new Button { Content = AT("确认发送", "Confirm send", "Confirmar envío"),
                Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            void UpdateDraft()
            {
                current = new ReplyReviewEdit(recipient.Text, subject.Text, message.Text, files.ToArray(), original.HasEml);
                var changed = !current.Matches(original);
                if (changed) edits[id] = current;
                else edits.Remove(id);
                save.IsEnabled = current.Valid && changed;
                send.IsEnabled = current.Valid;
            }
            recipient.TextChanged += (_, _) => UpdateDraft();
            subject.TextChanged += (_, _) => UpdateDraft();
            message.TextChanged += (_, _) => UpdateDraft();
            var fields = Stack(Note(AT("发件邮箱", "Sending mailbox", "Buzón remitente") + "  " + JsonText(draft, "mailbox")),
                recipient, subject, MailAttachmentPicker(files, UpdateDraft, horizontalFiles: true));
            if (original.HasEml) {
                var names = AgentItems(draft, "imported_attachments").Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString() ?? "").ToArray();
                fields.Children.Add(Note(AT("已载入 EML 邮件模板；内置附件会随邮件发送，修改正文将更新模板正文。", "An EML email template is loaded. Included attachments will be sent; editing the body updates the template body.", "Plantilla EML cargada. Se enviarán los adjuntos incluidos; editar el cuerpo actualiza el cuerpo de la plantilla.")));
                if (names.Length > 0) fields.Children.Add(Note(AT("EML 内置附件：", "Attachments included in EML: ", "Adjuntos incluidos en EML: ") + string.Join(" · ", names)));
            }
            fields.Spacing = 7;
            var actions = new Grid { ColumnSpacing = 8 };
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actions.Children.Add(discard);
            var saveAndSend = Row(save, send);
            Grid.SetColumn(saveAndSend, 1);
            actions.Children.Add(saveAndSend);
            var detail = new Grid { RowSpacing = 8, Padding = new Thickness(4, 2, 4, 3) };
            detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            detail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 48 });
            detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            detail.Children.Add(fields);
            Grid.SetRow(message, 1);
            detail.Children.Add(message);
            Grid.SetRow(actions, 2);
            detail.Children.Add(actions);
            editor.Content = detail;
            UpdateDraft();

            async Task ResolveDraft(bool? sendConfirmed)
            {
                if (fixture != null) return;
                var command = sendConfirmed.HasValue ? "rules_review" : "rules_draft_save";
                var arguments = new List<(string key, object? value)> {
                    ("id", id), ("conversation_id", JsonText(draft, "conversation_id"))
                };
                if (sendConfirmed.HasValue) arguments.Add(("confirmed", sendConfirmed.Value));
                if (sendConfirmed != false) arguments.Add(("edits", current.Payload));
                await AgentCall(command, arguments.ToArray());
                edits.Remove(id);
                if (sendConfirmed.HasValue) drafts = drafts.Where(row => JsonText(row, "id") != id).ToArray();
                else {
                    var updated = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(draft.GetRawText())!;
                    foreach (var field in JsonSerializer.SerializeToElement(current.Payload).EnumerateObject())
                        updated[field.Name] = field.Value.Clone();
                    drafts[index] = JsonSerializer.SerializeToElement(updated);
                }
                RenderDrafts();
                RefreshTab();
                await LoadCurrent();
                if (!sendConfirmed.HasValue) status.Text = AT("草稿已保存", "Draft saved", "Borrador guardado");
            }
            var confirmDiscard = new Button { Content = AT("丢弃", "Discard", "Descartar") };
            var keepDraft = new Button { Content = AT("取消", "Cancel", "Cancelar") };
            var confirmation = new Flyout { Content = Stack(
                Note(AT("丢弃这封邮件草稿？", "Discard this email draft?", "¿Descartar este borrador?")),
                Row(confirmDiscard, keepDraft)) };
            discard.Flyout = confirmation;
            keepDraft.Click += (_, _) => confirmation.Hide();
            confirmDiscard.Click += async (_, _) => {
                confirmation.Hide();
                await Run(() => ResolveDraft(false));
            };
            save.Click += async (_, _) => await Run(() => ResolveDraft(null));
            send.Click += async (_, _) => await Run(() => ResolveDraft(true));
        }

        async Task SelectTab(bool showLog)
        {
            if (busy || showingJournal == showLog) return;
            showingJournal = showLog;
            RefreshTab();
            await Run(LoadCurrent);
        }
        entries.SelectionChanged += (_, _) => { if (!updatingEntries) ShowDraft(); };
        draftsButton.Click += async (_, _) => await SelectTab(false);
        journalButton.Click += async (_, _) => await SelectTab(true);
        refresh.Click += async (_, _) => await Run(LoadCurrent);
        close.Click += (_, _) => dialog.Hide();
        dialog.Closing += (_, args) => { if (busy) args.Cancel = true; };
        ResizeDialog();
        RefreshTab();
        root.Changed += RootChanged;
        try {
            var pending = dialog.ShowAsync();
            present?.Invoke(dialog);
            await Run(LoadCurrent);
            await pending;
        } finally { root.Changed -= RootChanged; }
    }

    async Task VerifyReplyReviewLayout(Action<bool, string> check, Action<string>? capture)
    {
        using var document = JsonDocument.Parse("""
            {
              "drafts": [
                { "id": "draft-1", "mailbox": "secretary@example.test", "recipient": "client@example.test",
                  "subject": "会议时间确认", "body": "您好，已为您预留周四上午十点。期待与您见面。",
                  "attachments": ["C:\\Test\\会议议程.pdf"] },
                { "id": "draft-2", "mailbox": "secretary@example.test", "recipient": "team@example.test",
                  "subject": "项目资料", "body": "资料已整理，感谢确认。" }
              ],
              "entries": [
                { "time": "2026-12-02 14:00", "mailbox": "secretary@example.test",
                  "subject": "会议时间确认", "action": "reply", "status": "pending" }
              ]
            }
            """);

        static T? FindReviewElement<T>(DependencyObject parent, string id) where T : FrameworkElement
        {
            if (parent is T match && AutomationProperties.GetAutomationId(match) == id) return match;
            for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++) {
                var child = FindReviewElement<T>(VisualTreeHelper.GetChild(parent, index), id);
                if (child != null) return child;
            }
            return null;
        }

        foreach (var showLog in new[] { false, true }) {
            ContentDialog? dialog = null;
            var task = ShowAgentPendingReplies(showLog, _ => document.RootElement, opened => dialog = opened);
            try {
                await Task.Delay(350);
                layout.UpdateLayout();
                var panel = dialog?.Content as Grid ?? throw new InvalidOperationException("Reply review dialog did not open");
                if (showLog) {
                    var journal = FindReviewElement<ListView>(panel, "ReplyReviewJournal");
                    check(journal is { Visibility: Visibility.Visible } && journal.Items.Count == 1 && journal.ActualHeight > 120,
                        "Reply review shows the automation journal in the same dialog layout");
                    capture?.Invoke("reply-review-log");
                } else {
                    var list = FindReviewElement<ListView>(panel, "ReplyReviewDrafts");
                    var editor = FindReviewElement<ContentControl>(panel, "ReplyReviewEditor");
                    check(list?.Items.Count == 2 && list.ActualWidth >= 120 && editor?.ActualWidth > list.ActualWidth,
                        "Reply review renders the draft list alongside the editable details");
                    capture?.Invoke("reply-review");
                    var message = (TextBox)((Grid)editor!.Content).Children[1];
                    message.Text = "已更改草稿";
                    await Task.Delay(50);
                    list!.SelectedIndex = 1;
                    list.SelectedIndex = 0;
                    check(((TextBox)((Grid)editor.Content).Children[1]).Text == "已更改草稿",
                        "Reply review keeps unsaved edits when switching drafts");
                }
            } finally {
                if (dialog != null && !task.IsCompleted) {
                    try { dialog.Hide(); }
                    catch (ArgumentException) { }
                }
                await task;
            }
        }
    }
}
