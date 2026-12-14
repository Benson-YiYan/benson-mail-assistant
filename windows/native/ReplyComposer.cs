using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BensonMail;

sealed partial class MainWindow
{
    ContentControl MailAttachmentPicker(List<string> paths, Action? changed = null, bool horizontalFiles = false, Action<Action>? registerRefresh = null)
    {
        var files = Stack();
        var add = new Button { Content = AT("添加附件", "Add attachments", "Añadir adjuntos") };
        UIElement fileList = files;
        if (horizontalFiles) {
            files.Orientation = Orientation.Horizontal;
            fileList = new ScrollViewer { Content = files, HorizontalScrollMode = ScrollMode.Enabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        }
        void RefreshFiles() {
            files.Children.Clear();
            foreach (var path in paths) {
                var remove = new Button { Content = AT("移除", "Remove", "Quitar") };
                remove.Click += (_, _) => { paths.Remove(path); RefreshFiles(); changed?.Invoke(); };
                var name = Path.GetFileName(path);
                if (horizontalFiles) {
                    var label = Note(name);
                    label.MaxWidth = 170;
                    label.TextWrapping = TextWrapping.NoWrap;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    remove.Content = Row(new SymbolIcon(Symbol.Cancel), label);
                    ToolTipService.SetToolTip(remove, AT("移除", "Remove", "Quitar") + " " + name);
                    files.Children.Add(remove);
                } else files.Children.Add(Row(Note(name), remove));
            }
            fileList.Visibility = paths.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            add.IsEnabled = paths.Count < 10;
        }
        add.Click += async (_, _) => {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            foreach (var file in await picker.PickMultipleFilesAsync())
                if (paths.Count < 10 && !paths.Contains(file.Path)) paths.Add(file.Path);
            RefreshFiles();
            changed?.Invoke();
        };
        RefreshFiles();
        registerRefresh?.Invoke(RefreshFiles);
        var panel = Stack(add, fileList);
        if (horizontalFiles) panel.Spacing = 4;
        return new ContentControl { Content = panel, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    }

    async Task ReplyDraft()
    {
        if (SelectedReport is not Report report) return;
        var tone = new ComboBox { Header = L.T("语气"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var text in new[] { "正式", "友好", "简短" }) tone.Items.Add(L.T(text)); tone.SelectedIndex = 0;
        var language = new ComboBox { Header = L.T("草稿语言"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var text in new[] { L.T("跟随来信语言"), "简体中文", "English", "Español" }) language.Items.Add(text); language.SelectedIndex = 0;
        var instructions = new TextBox { Header = L.T("补充要求"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 80 };
        var draft = new TextBox { Header = L.T("可编辑的回复草稿"), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 220 };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var recipient = new TextBox { Header = L.T("收件人"), Text = report.sender_email };
        var subject = new TextBox { Header = L.T("主题"), Text = report.title.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? report.title : "Re: " + report.title };
        var attachments = new List<string>();
        var importedAttachments = new List<string>();
        var importedAttachmentLabel = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        Action refreshAttachments = () => { };
        var attachmentEditor = MailAttachmentPicker(attachments, registerRefresh: refresh => refreshAttachments = refresh);
        string draftPath = "";
        var saveDraft = new Button { Content = L.T("保存本地草稿"), IsEnabled = false };
        var generate = new Button { Content = L.T("生成草稿") };
        var importEml = new Button { Content = AT("导入 EML", "Import EML", "Importar EML") };
        var sent = false;
        var mailbox = new ComboBox { Header = L.T("发送邮箱"), HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var profile in mailboxProfiles) mailbox.Items.Add(new ComboBoxItem { Content = JsonText(profile, "account"), Tag = JsonText(profile, "id") });
        mailbox.SelectedIndex = mailboxProfiles.FindIndex(profile => JsonText(profile, "id") == SelectedMailboxDraftId);
        if (mailbox.SelectedIndex < 0 && mailbox.Items.Count > 0) mailbox.SelectedIndex = 0;
        var send = new Button { Content = L.T("发送"), IsEnabled = false };
        var review = new Button { Content = L.T("确认发送"), Visibility = Visibility.Collapsed };
        var cancelReview = new Button { Content = L.T("取消"), Visibility = Visibility.Collapsed };
        var reviewContent = new StackPanel { Spacing = 8, Visibility = Visibility.Collapsed };
        var reviewedMailbox = ""; var reviewedRecipient = ""; var reviewedSubject = ""; var reviewedBody = "";
        var sending = false;
        var generating = false;
        var emlLoaded = false;
        void UpdateSend() {
            saveDraft.IsEnabled = !sent && !sending && !generating && (!string.IsNullOrWhiteSpace(draft.Text) || emlLoaded);
            send.IsEnabled = !sent && !sending && !generating && !string.IsNullOrWhiteSpace(subject.Text) &&
            (!string.IsNullOrWhiteSpace(draft.Text) || emlLoaded) && !string.IsNullOrWhiteSpace(recipient.Text) && mailbox.SelectedIndex >= 0;
        }
        void EndReview() {
            review.Visibility = cancelReview.Visibility = reviewContent.Visibility = Visibility.Collapsed;
            tone.IsEnabled = language.IsEnabled = instructions.IsEnabled = generate.IsEnabled = importEml.IsEnabled = !sent && !sending;
            recipient.IsEnabled = subject.IsEnabled = draft.IsEnabled = mailbox.IsEnabled = !sent && !sending;
            attachmentEditor.IsEnabled = !sent && !sending;
            saveDraft.IsEnabled = !sent && !sending && (!string.IsNullOrWhiteSpace(draft.Text) || emlLoaded);
            UpdateSend();
        }
        var copy = new Button { Content = L.T("复制草稿"), IsEnabled = false };
        generate.Click += async (_, _) => {
            generating = true; generate.IsEnabled = false; saveDraft.IsEnabled = false; UpdateSend(); status.Text = L.T("正在生成草稿…");
            try {
                var result = await Assistant("reply_draft", new { path = report.path, instructions = instructions.Text,
                    tone = new[] { "formal", "friendly", "brief" }[Math.Max(0, tone.SelectedIndex)],
                    language = new[] { "auto", "zh", "en", "es" }[Math.Max(0, language.SelectedIndex)] });
                draft.Text = JsonText(result, "draft"); copy.IsEnabled = draft.Text.Length > 0;
                recipient.Text = JsonText(result, "recipient"); subject.Text = JsonText(result, "subject");
                draftPath = JsonText(result, "draft_path", JsonText(result, "path")); saveDraft.IsEnabled = draftPath.Length > 0;
                emlLoaded = false;
                importedAttachments.Clear(); importedAttachmentLabel.Visibility = Visibility.Collapsed;
                status.Text = L.T("收件人：") + JsonText(result, "recipient") + "\n" + L.T("主题：") + JsonText(result, "subject") + "\n" +
                    L.T("草稿未发送。请核对收件人、日期、金额和承诺。");
            } catch (Exception error) { status.Text = L.T(error.Message); PresentError(error.Message); }
            finally { generating = false; generate.IsEnabled = !sent; saveDraft.IsEnabled = draftPath.Length > 0 && !sent; UpdateSend(); }
        };
        importEml.Click += async (_, _) => {
            if (sent || sending || generating) return;
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add(".eml");
            var file = await picker.PickSingleFileAsync();
            if (file == null) return;
            generating = true;
            importEml.IsEnabled = generate.IsEnabled = false;
            UpdateSend();
            try {
                var result = await Assistant("reply_import_eml", new { eml_path = file.Path, report_path = report.path, draft_path = draftPath });
                draftPath = JsonText(result, "draft_path", JsonText(result, "path"));
                emlLoaded = !string.IsNullOrWhiteSpace(JsonText(result, "eml_template"));
                draft.Text = JsonText(result, "draft");
                subject.Text = JsonText(result, "subject");
                // Preserve any current reply address; only fill an empty field.
                if (string.IsNullOrWhiteSpace(recipient.Text)) recipient.Text = JsonText(result, "recipient");
                attachments.Clear();
                foreach (var item in AgentItems(result, "attachments")) {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is string path) attachments.Add(path);
                }
                refreshAttachments();
                importedAttachments.Clear();
                foreach (var item in AgentItems(result, "imported_attachments"))
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is string name) importedAttachments.Add(name);
                importedAttachmentLabel.Text = AT("EML 内置附件：", "Attachments included in EML: ", "Adjuntos incluidos en EML: ") + string.Join(" · ", importedAttachments);
                importedAttachmentLabel.Visibility = importedAttachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                status.Text = AT("已导入邮件模板，请核对收件人、主题、正文和附件后发送。", "Email template imported. Check the recipient, subject, body and attachments before sending.", "Plantilla importada. Comprueba destinatario, asunto, cuerpo y adjuntos antes de enviar.");
            } catch (Exception error) { status.Text = L.T(error.Message); PresentError(error.Message); }
            finally { generating = false; importEml.IsEnabled = generate.IsEnabled = !sent; UpdateSend(); }
        };
        saveDraft.Click += async (_, _) => {
            saveDraft.IsEnabled = false;
            try { var saved = await Assistant("draft_save", new { draft_path = draftPath, report_path = report.path, draft = draft.Text, recipient = recipient.Text, subject = subject.Text, attachments = attachments.ToArray() }); draftPath = JsonText(saved, "path", draftPath); status.Text = L.T("本地草稿已保存，尚未发送。"); }
            catch (Exception error) { status.Text = L.T(error.Message); PresentError(error.Message); }
            finally { saveDraft.IsEnabled = true; }
        };
        copy.Click += (_, _) => { var data = new DataPackage(); data.SetText(draft.Text); Clipboard.SetContent(data); status.Text = L.T("草稿已复制，尚未发送。"); };
        subject.TextChanged += (_, _) => UpdateSend();
        draft.TextChanged += (_, _) => { copy.IsEnabled = draft.Text.Length > 0; UpdateSend(); }; recipient.TextChanged += (_, _) => UpdateSend();
        mailbox.SelectionChanged += (_, _) => UpdateSend();
        cancelReview.Click += (_, _) => EndReview();
        send.Click += (_, _) => {
            if (!send.IsEnabled || mailbox.SelectedItem is not ComboBoxItem selected) return;
            reviewedMailbox = selected.Tag as string ?? "";
            reviewedRecipient = recipient.Text; reviewedSubject = subject.Text; reviewedBody = draft.Text;
            reviewContent.Children.Clear();
            reviewContent.Children.Add(Heading(L.T("确认发送邮件")));
            reviewContent.Children.Add(Note(L.T("你确定发送以下内容给") + reviewedRecipient + L.T("吗？")));
            reviewContent.Children.Add(Note(L.T("发件邮箱") + "：" + selected.Content));
            reviewContent.Children.Add(Note(L.T("收件邮箱") + "：" + reviewedRecipient));
            reviewContent.Children.Add(Note(L.T("主题") + "：" + reviewedSubject));
            if (importedAttachments.Count > 0) reviewContent.Children.Add(Note(AT("EML 内置附件：", "Attachments included in EML: ", "Adjuntos incluidos en EML: ") + string.Join(" · ", importedAttachments)));
            if (attachments.Count > 0) reviewContent.Children.Add(Note(string.Join(" · ", attachments.Select(Path.GetFileName))));
            attachmentEditor.IsEnabled = false;
            reviewContent.Children.Add(new TextBlock { Text = reviewedBody, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
            if (emlLoaded && string.IsNullOrWhiteSpace(reviewedBody)) reviewContent.Children.Add(Note(AT("此模板没有可显示的文本正文，将发送 EML 中的图片、格式及附件内容。", "This template has no displayable text body; its EML image, formatting and attachment content will be sent.", "Esta plantilla no tiene texto visible; se enviarán su contenido EML, imágenes, formato y adjuntos.")));
            review.Visibility = cancelReview.Visibility = reviewContent.Visibility = Visibility.Visible;
            tone.IsEnabled = language.IsEnabled = instructions.IsEnabled = generate.IsEnabled = importEml.IsEnabled = false;
            recipient.IsEnabled = subject.IsEnabled = draft.IsEnabled = mailbox.IsEnabled = saveDraft.IsEnabled = send.IsEnabled = false;
        };
        review.Click += async (_, _) => {
            if (sending || sent || reviewedMailbox.Length == 0) return;
            sending = true; review.IsEnabled = cancelReview.IsEnabled = false; status.Text = L.T("正在发送…");
            try {
                var saved = await Assistant("draft_save", new { draft_path = draftPath, report_path = report.path, draft = reviewedBody, recipient = reviewedRecipient, subject = reviewedSubject, attachments = attachments.ToArray() });
                draftPath = JsonText(saved, "path", draftPath);
                var result = await Assistant("reply_send", new { draft_path = draftPath, report_path = report.path, draft = reviewedBody,
                    recipient = reviewedRecipient, subject = reviewedSubject, mailbox_id = reviewedMailbox, confirmed = true });
                sent = result.TryGetProperty("sent", out var delivered) && delivered.ValueKind == JsonValueKind.True;
                if (!sent) throw new InvalidOperationException(L.T("发送失败，请检查邮箱设置。"));
                send.Content = L.T("邮件已发送");
                status.Text = result.TryGetProperty("draft_status_saved", out var persisted) && persisted.ValueKind == JsonValueKind.False
                    ? L.T("邮件已发送，但本机草稿状态保存失败；请检查已发送邮件。") : L.T("邮件已发送");
            } catch (Exception error) { status.Text = L.T(error.Message); PresentError(error.Message); }
            finally { sending = false; review.IsEnabled = cancelReview.IsEnabled = true; EndReview(); }
        };
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("回复"), CloseButtonText = L.T("关闭"),
            Content = Scroll(Stack(tone, language, instructions, Row(generate, importEml, copy, saveDraft), recipient, subject, importedAttachmentLabel, attachmentEditor, draft, mailbox, send, reviewContent, Row(review, cancelReview), status)) };
        dialog.Closing += (_, args) => { if (sending) args.Cancel = true; };
        dialog.Opened += async (_, _) => {
            var previousRecipient = recipient.Text; var previousSubject = subject.Text;
            try {
                var context = await Assistant("reply_context", new { path = report.path });
                var address = JsonText(context, "recipient"); var title = JsonText(context, "subject");
                if (recipient.Text == previousRecipient && address.Length > 0) recipient.Text = address;
                if (subject.Text == previousSubject && title.Length > 0) subject.Text = title;
            } catch (Exception error) { status.Text = L.T(error.Message); PresentError(error.Message); }
        };
        UpdateSend();
        await dialog.ShowAsync();
    }
}
