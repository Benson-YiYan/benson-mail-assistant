using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BensonMail;

sealed partial class MainWindow
{
    static string[] AgentRuleFields => new[] { "body", "subject", "sender", "mailbox" };
    static string[] AgentRuleComparisons => new[] { "equals", "contains", "not_contains" };
    static string[] AgentRuleActions => new[] { "move", "save", "trash", "attachments", "reply" };
    static string RuleField(string key) => key switch {
        "subject" => AT("标题", "Subject", "Asunto"),
        "sender" => AT("发件人", "Sender", "Remitente"),
        "mailbox" => AT("收件邮箱", "Receiving mailbox", "Buzón receptor"),
        _ => AT("正文", "Body", "Mensaje")
    };
    static string RuleComparison(string key) => key switch {
        "equals" => AT("是", "Equals", "Es"),
        "not_contains" => AT("不包括", "Does not contain", "No contiene"),
        _ => AT("包括", "Contains", "Contiene")
    };
    static string RuleAction(string key) => key switch {
        "move" => AT("移动到邮箱文件夹", "Move to mail folder", "Mover a carpeta de correo"),
        "save" => AT("保存邮件到电脑", "Save email to computer", "Guardar correo en el equipo"),
        "trash" => AT("移至垃圾箱", "Move to Trash", "Mover a la papelera"),
        "attachments" => AT("下载附件", "Download attachments", "Descargar adjuntos"),
        "reply" => AT("自动回复", "Automatic reply", "Respuesta automática"),
        _ => key
    };
    static string DescribeAgentRule(JsonElement rule)
    {
        var action = RuleAction(JsonText(rule, "action"));
        var value = JsonText(rule, "value");
        var condition = value.Length == 0
            ? AT("所有来信", "All incoming mail", "Todo el correo entrante")
            : RuleField(JsonText(rule, "field")) + " " + RuleComparison(JsonText(rule, "comparison")) + " " + value;
        var prefix = rule.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False
            ? AT("已停用 · ", "Disabled · ", "Desactivada · ") : "";
        return prefix + condition + " → " + action;
    }

    static string RuleFingerprint(IEnumerable<JsonElement> rules) => JsonSerializer.Serialize(rules.Select(rule => new {
        field = JsonText(rule, "field"), comparison = JsonText(rule, "comparison"), value = JsonText(rule, "value"),
        action = JsonText(rule, "action"), destination = JsonText(rule, "destination"), tone = JsonText(rule, "tone"),
        instructions = JsonText(rule, "instructions"),
        enabled = rule.TryGetProperty("enabled", out var e) && e.ValueKind == JsonValueKind.True,
        remind = rule.TryGetProperty("remind", out var r) && r.ValueKind == JsonValueKind.True
    }));

    async Task ShowAgentRules()
    {
        var result = await AgentCall("rules");
        var rules = AgentItems(result, "rules").ToList();
        var baseline = RuleFingerprint(rules);
        while (true) {
            var entries = new ListView { MaxHeight = 280, MinHeight = 75 };
            foreach (var rule in rules) entries.Items.Add(DescribeAgentRule(rule));
            if (rules.Count > 0) entries.SelectedIndex = 0;
            var operation = new ComboBox { Header = AT("操作", "Action", "Acción") };
            foreach (var label in new[] { AT("新建规则", "New rule", "Nueva regla"),
                AT("编辑所选规则", "Edit selected rule", "Editar regla"),
                AT("删除所选规则", "Delete selected rule", "Eliminar regla"),
                AT("预览匹配邮件", "Preview matching mail", "Previsualizar coincidencias"),
                AT("查看执行记录", "View rule history", "Ver historial de reglas"),
                AT("审核待发送回复", "Review pending replies", "Revisar respuestas pendientes")
            }) operation.Items.Add(label);
            operation.SelectedIndex = 0;
            var dialog = new ContentDialog { XamlRoot = layout.XamlRoot,
                Title = AT("来信自动规则", "Incoming mail rules", "Reglas de correo entrante"),
                Content = Stack(entries, operation), PrimaryButtonText = AT("继续", "Continue", "Continuar"),
                SecondaryButtonText = AT("保存", "Save", "Guardar"), IsSecondaryButtonEnabled = RuleFingerprint(rules) != baseline,
                CloseButtonText = AT("关闭", "Close", "Cerrar") };
            var decision = await dialog.ShowAsync();
            if (decision == ContentDialogResult.Secondary) {
                await AgentCall("rules_save", ("rules", rules));
                baseline = RuleFingerprint(rules);
                continue;
            }
            if (decision != ContentDialogResult.Primary) {
                if (RuleFingerprint(rules) == baseline || await AgentConfirm(
                    AT("放弃未保存的来信规则？", "Discard unsaved incoming rules?", "¿Descartar las reglas sin guardar?"), "")) return;
                continue;
            }
            var index = entries.SelectedIndex;
            switch (operation.SelectedIndex) {
                case 0:
                case 1:
                    var edit = operation.SelectedIndex == 1;
                    if (edit && index < 0) break;
                    var rule = await EditAgentRule(edit ? rules[index] : default);
                    if (rule == null) break;
                    var row = JsonSerializer.SerializeToElement(rule);
                    if (edit) rules[index] = row;
                    else rules.Add(row);
                    break;
                case 2:
                    if (index < 0 || !await AgentConfirm(AT("删除规则", "Delete rule", "Eliminar regla"), DescribeAgentRule(rules[index]))) break;
                    rules.RemoveAt(index);
                    break;
                case 3:
                    var preview = await AgentCall("rules_preview", ("rules", index >= 0 ? new[] { rules[index] } : rules.ToArray()));
                    var rows = AgentItems(preview, "matches").Select(item =>
                        JsonText(item, "mailbox") + " · " + JsonText(item, "subject") + " → " + RuleAction(JsonText(item, "action")));
                    await ShowRuleInfo(AT("匹配预览", "Match preview", "Vista previa"), rows,
                        AT("暂无匹配邮件。", "No matching mail.", "No hay coincidencias."));
                    break;
                case 4:
                    var history = await AgentCall("rules_log");
                    var events = AgentItems(history, "entries").Select(item =>
                        string.Join(" · ", new[] { JsonText(item, "time"), JsonText(item, "mailbox"), JsonText(item, "subject"),
                            RuleAction(JsonText(item, "action")), JsonText(item, "status"), JsonText(item, "error") }.Where(line => line.Length > 0)));
                    await ShowRuleInfo(AT("规则执行记录", "Rule history", "Historial de reglas"), events,
                        AT("暂无执行记录。", "No rule activity.", "Aún no hay actividad."));
                    break;
                case 5:
                    await ShowAgentPendingReplies();
                    break;
            }
        }
    }

    async Task ShowAgentPendingReplies()
    {
        while (true) {
            var snapshot = await AgentCall("rules_pending");
            var drafts = AgentItems(snapshot, "drafts").ToArray();
            var title = AT("回复审核", "Reply review", "Revisión de respuestas");
            if (drafts.Length == 0) {
                await ShowRuleInfo(title, Array.Empty<string>(), AT("没有待审核的回复。", "No replies awaiting review.", "No hay respuestas pendientes."));
                return;
            }
            var list = new ListView { MaxHeight = 290 };
            foreach (var item in drafts) list.Items.Add(JsonText(item, "mailbox") + " · " + JsonText(item, "subject"));
            list.SelectedIndex = 0;
            var select = new ContentDialog { XamlRoot = layout.XamlRoot, Title = title, Content = list,
                PrimaryButtonText = AT("查看", "View", "Ver"), CloseButtonText = AT("关闭", "Close", "Cerrar") };
            if (await select.ShowAsync() != ContentDialogResult.Primary || list.SelectedIndex < 0) return;
            var draft = drafts[list.SelectedIndex];
            var recipient = new TextBox { Header = AT("收件人", "Recipient", "Destinatario"), Text = JsonText(draft, "recipient") };
            var subject = new TextBox { Header = AT("主题", "Subject", "Asunto"), Text = JsonText(draft, "subject") };
            var body = new TextBox { Header = AT("正文", "Message body", "Cuerpo del mensaje"), Text = JsonText(draft, "body"),
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 150 };
            var attachments = AgentItems(draft, "attachments").Select(item => item.GetString() ?? "").ToList();
            var attachmentEditor = MailAttachmentPicker(attachments);
            var status = Note("");
            var save = new Button { Content = AT("保存草稿", "Save draft", "Guardar borrador") };
            var editorContent = Stack(Note(AT("发件邮箱", "Sending mailbox", "Buzón remitente") + ": " + JsonText(draft, "mailbox")),
                recipient, subject, body, attachmentEditor, Row(save, status));
            var editor = new ContentControl { Content = editorContent, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            var review = new ContentDialog { XamlRoot = layout.XamlRoot,
                Title = AT("审核邮件草稿", "Review email draft", "Revisar borrador"),
                Content = new ScrollViewer { MaxHeight = 410, Content = editor },
                PrimaryButtonText = AT("确认发送", "Confirm send", "Confirmar envío"),
                SecondaryButtonText = AT("丢弃", "Discard", "Descartar"),
                CloseButtonText = AT("稍后处理", "Review later", "Revisar más tarde"),
                DefaultButton = ContentDialogButton.Close };
            var id = JsonText(draft, "id"); var conversation = JsonText(draft, "conversation_id");
            object Edits() => new { recipient = recipient.Text, subject = subject.Text, body = body.Text, attachments = attachments.ToArray() };
            bool valid() => !string.IsNullOrWhiteSpace(recipient.Text) && !string.IsNullOrWhiteSpace(subject.Text) && !string.IsNullOrWhiteSpace(body.Text);
            void update() => save.IsEnabled = review.IsPrimaryButtonEnabled = valid();
            recipient.TextChanged += (_, _) => update(); subject.TextChanged += (_, _) => update(); body.TextChanged += (_, _) => update();
            var saving = false;
            review.Closing += (_, args) => { if (saving) args.Cancel = true; };
            save.Click += async (_, _) => {
                saving = true; editor.IsEnabled = false; review.IsPrimaryButtonEnabled = false;
                try {
                    await AgentCall("rules_draft_save", ("id", id), ("conversation_id", conversation), ("edits", Edits()));
                    status.Text = AT("草稿已保存", "Draft saved", "Borrador guardado");
                } catch (Exception error) { status.Text = error.Message; }
                finally { saving = false; editor.IsEnabled = true; update(); }
            };
            update();
            var decision = await review.ShowAsync();
            if (decision != ContentDialogResult.None)
                await AgentCall("rules_review", ("id", id), ("conversation_id", conversation),
                    ("confirmed", decision == ContentDialogResult.Primary), ("edits", Edits()));
        }
    }

    async Task ShowRuleInfo(string title, IEnumerable<string> rows, string empty)
    {
        var text = string.Join("\n", rows);
        await new ContentDialog { XamlRoot = layout.XamlRoot, Title = title,
            Content = new ScrollViewer { MaxHeight = 320, Content = new TextBlock {
                Text = text.Length == 0 ? empty : text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
            } },
            CloseButtonText = AT("关闭", "Close", "Cerrar")
        }.ShowAsync();
    }

    async Task<Dictionary<string, object?>?> EditAgentRule(JsonElement rule)
    {
        static ComboBox Choice(string header, string[] keys, Func<string, string> label, string value, int fallback)
        {
            var choice = new ComboBox { Header = header, HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var key in keys) choice.Items.Add(label(key));
            var index = Array.IndexOf(keys, value);
            choice.SelectedIndex = index < 0 ? fallback : index;
            return choice;
        }
        bool Flag(string name, bool fallback) => rule.ValueKind == JsonValueKind.Object && rule.TryGetProperty(name, out var flag)
            ? flag.ValueKind == JsonValueKind.True : fallback;
        var action = Choice(AT("来信处理", "Incoming action", "Acción para entradas"), AgentRuleActions, RuleAction, JsonText(rule, "action"), 0);
        var field = Choice(AT("匹配字段", "Match field", "Campo"), AgentRuleFields, RuleField, JsonText(rule, "field"), 0);
        var compare = Choice(AT("匹配方式", "Match type", "Tipo de coincidencia"), AgentRuleComparisons, RuleComparison, JsonText(rule, "comparison"), 1);
        var value = new TextBox { Header = AT("匹配文字", "Match text", "Texto de coincidencia"), Text = JsonText(rule, "value") };
        var destination = new TextBox { Header = AT("目标文件夹或路径", "Destination folder or path", "Carpeta o ruta de destino"), Text = JsonText(rule, "destination") };
        var tone = new TextBox { Header = AT("语气（可选）", "Tone (optional)", "Tono (opcional)"), Text = JsonText(rule, "tone") };
        var instructions = new TextBox { Header = AT("回复要求（可选）", "Reply instructions (optional)", "Instrucciones de respuesta (opcional)"),
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = JsonText(rule, "instructions") };
        var enabled = new CheckBox { Content = AT("启用规则", "Enable rule", "Activar regla"), IsChecked = Flag("enabled", true) };
        var remind = new CheckBox { Content = AT("自动回复前提醒", "Notify before automatic replies", "Avisar antes de responder"), IsChecked = Flag("remind", false) };
        var all = new CheckBox { Content = AT("自动回复所有邮件", "Automatically reply to all mail", "Responder a todos los correos"),
            IsChecked = JsonText(rule, "action") == "reply" && value.Text.Length == 0 };
        var browse = new Button { Content = AT("浏览…", "Browse…", "Examinar…") };
        browse.Click += async (_, _) => {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null) destination.Text = folder.Path;
        };
        var target = Stack(destination, browse);
        var conditions = Stack(field, compare, value);
        var respondent = Stack(all, tone, instructions, remind);
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot,
            Title = AT("编辑来信规则", "Edit incoming mail rule", "Editar regla de correo"),
            Content = new ScrollViewer { MaxHeight = 490, Content = Stack(enabled, action, respondent, conditions, target) },
            PrimaryButtonText = AT("应用", "Apply", "Aplicar"), CloseButtonText = AT("取消", "Cancel", "Cancelar") };
        void RefreshForm()
        {
            var key = AgentRuleActions[action.SelectedIndex];
            respondent.Visibility = key == "reply" ? Visibility.Visible : Visibility.Collapsed;
            conditions.Visibility = key == "reply" && all.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            target.Visibility = key is "move" or "save" or "attachments" ? Visibility.Visible : Visibility.Collapsed;
            browse.Visibility = key is "save" or "attachments" ? Visibility.Visible : Visibility.Collapsed;
            dialog.IsPrimaryButtonEnabled = (conditions.Visibility == Visibility.Collapsed || value.Text.Trim().Length > 0)
                && (target.Visibility == Visibility.Collapsed || destination.Text.Trim().Length > 0);
        }
        action.SelectionChanged += (_, _) => RefreshForm();
        all.Checked += (_, _) => RefreshForm(); all.Unchecked += (_, _) => RefreshForm();
        value.TextChanged += (_, _) => RefreshForm(); destination.TextChanged += (_, _) => RefreshForm();
        RefreshForm();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        var result = rule.ValueKind == JsonValueKind.Object
            ? JsonSerializer.Deserialize<Dictionary<string, object?>>(rule.GetRawText())!
            : new Dictionary<string, object?>();
        result["enabled"] = enabled.IsChecked == true;
        result["field"] = AgentRuleFields[field.SelectedIndex];
        result["comparison"] = AgentRuleComparisons[compare.SelectedIndex];
        result["action"] = AgentRuleActions[action.SelectedIndex];
        result["value"] = action.SelectedIndex == 4 && all.IsChecked == true ? "" : value.Text.Trim();
        result["destination"] = target.Visibility == Visibility.Visible ? destination.Text.Trim() : "";
        result["tone"] = tone.Text.Trim(); result["instructions"] = instructions.Text.Trim(); result["remind"] = remind.IsChecked == true;
        return result;
    }
}
