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
        "sender" => AT("发件邮箱", "Sender email", "Correo del remitente"),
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
    sealed record RuleEditor(FrameworkElement View, Func<object> Data, Func<bool> Valid, Button Up, Button Down, Button Delete, Action<JsonElement> Saved);

    async Task ShowAgentRules() => await ShowAgentRules(await AgentCall("rules"));

    async Task ShowAgentRules(JsonElement result, Action<ContentDialog>? opened = null)
    {
        var rules = new List<RuleEditor>();
        var rows = new StackPanel { Spacing = 8, Padding = new Thickness(0, 0, 8, 0) };
        var entries = Scroll(rows);
        var empty = Note(AT("还没有来信规则", "No incoming mail rules", "Aún no hay reglas de correo entrante"));
        var matches = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var matchScroll = Scroll(matches);
        matchScroll.MaxHeight = 120;
        matchScroll.Visibility = Visibility.Collapsed;
        var status = Note("");
        status.IsTextSelectionEnabled = true;
        status.Visibility = Visibility.Collapsed;
        var busy = false;
        var initializing = true;
        var allowDiscard = false;
        var baseline = "";
        var add = new Button { Content = Row(new SymbolIcon(Symbol.Add), new TextBlock {
            Text = AT("添加规则", "Add rule", "Añadir regla"), VerticalAlignment = VerticalAlignment.Center }) };
        var preview = new Button { Content = AT("试跑", "Preview matches", "Simular reglas") };
        var close = new Button { Content = AT("关闭", "Close", "Cerrar") };
        var save = new Button { Content = AT("保存", "Save", "Guardar"), Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        var keepEditing = new Button { Content = AT("继续编辑", "Keep editing", "Seguir editando") };
        var discard = new Button { Content = AT("放弃更改", "Discard changes", "Descartar cambios") };
        var confirmation = Stack(Note(AT("放弃未保存的来信规则？", "Discard unsaved rules?", "¿Descartar las reglas sin guardar?")), Row(keepEditing, discard));
        confirmation.Visibility = Visibility.Collapsed;

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(Heading(AT("来信规则", "Incoming mail rules", "Reglas de correo entrante")));
        Grid.SetColumn(add, 1); header.Children.Add(add);
        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var progress = new ConversationBusyIndicator();
        footer.Children.Add(Row(progress, preview));
        var footerActions = Row(close, save);
        Grid.SetColumn(footerActions, 1); footer.Children.Add(footerActions);
        var rulesBody = new Grid();
        rulesBody.Children.Add(entries);
        rulesBody.Children.Add(empty);
        var content = new Grid { Width = Math.Min(720, Math.Max(480, layout.ActualWidth - 64)),
            Height = Math.Min(550, Math.Max(340, layout.ActualHeight - 90)), RowSpacing = 12 };
        var sections = new FrameworkElement[] { header, rulesBody, matchScroll, status, confirmation, footer };
        for (var index = 0; index < sections.Length; index++) {
            content.RowDefinitions.Add(new RowDefinition { Height = index == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(sections[index], index); content.Children.Add(sections[index]);
        }
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Content = content, FontFamily = MailTypography.Font };
        dialog.Resources["ContentDialogMaxWidth"] = content.Width + 64;
        dialog.Resources["ContentDialogMinWidth"] = content.Width + 48;

        object[] Data() => rules.Select(rule => rule.Data()).ToArray();
        bool Dirty() => JsonSerializer.Serialize(Data()) != baseline;
        void Refresh()
        {
            var valid = rules.All(rule => rule.Valid());
            save.IsEnabled = !busy && valid && Dirty();
            preview.IsEnabled = !busy && valid;
            add.IsEnabled = !busy && rules.Count < 100;
            close.IsEnabled = entries.IsEnabled = !busy;
            empty.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            progress.IsActive = busy;
            for (var index = 0; index < rules.Count; index++) {
                rules[index].Up.IsEnabled = index > 0;
                rules[index].Down.IsEnabled = index < rules.Count - 1;
            }
        }
        void Status(string message)
        {
            status.Text = message;
            status.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        void Changed()
        {
            if (initializing) return;
            Status("");
            matchScroll.Visibility = Visibility.Collapsed;
            confirmation.Visibility = Visibility.Collapsed;
            Refresh();
        }
        void Move(RuleEditor editor, int offset)
        {
            var index = rules.IndexOf(editor);
            var target = index + offset;
            if (target < 0 || target >= rules.Count) return;
            rules.RemoveAt(index); rules.Insert(target, editor);
            rows.Children.RemoveAt(index); rows.Children.Insert(target, editor.View);
            Changed();
        }
        void Append(JsonElement value)
        {
            var editor = BuildAgentRuleEditor(value, Changed);
            editor.Up.Click += (_, _) => Move(editor, -1);
            editor.Down.Click += (_, _) => Move(editor, 1);
            editor.Delete.Click += (_, _) => {
                rules.Remove(editor);
                rows.Children.Remove(editor.View);
                Changed();
            };
            rules.Add(editor);
            rows.Children.Add(editor.View);
        }
        async Task Perform(bool persist)
        {
            busy = true;
            confirmation.Visibility = Visibility.Collapsed;
            Refresh();
            Status("");
            try {
                var data = Data();
                var response = await AgentCall(persist ? "rules_save" : "rules_preview", ("rules", data));
                if (persist) {
                    var savedRules = AgentItems(response, "rules").ToArray();
                    for (var index = 0; index < Math.Min(rules.Count, savedRules.Length); index++) rules[index].Saved(savedRules[index]);
                    baseline = JsonSerializer.Serialize(Data());
                    Status(AT("已保存来信规则", "Incoming mail rules saved", "Reglas guardadas"));
                } else {
                    var labels = AgentItems(response, "matches").Select(item => string.Join(" · ", new[] {
                        JsonText(item, "mailbox"), JsonText(item, "subject"), RuleAction(JsonText(item, "action")) })).ToArray();
                    matches.Text = labels.Length > 0 ? string.Join("\n", labels) :
                        AT("没有匹配的邮件", "No matching messages", "No hay correos que coincidan");
                    matchScroll.Visibility = Visibility.Visible;
                }
            } catch (Exception error) { Status(L.T(error.Message)); PresentError(error.Message); }
            finally { busy = false; Refresh(); }
        }

        foreach (var rule in AgentItems(result, "rules")) Append(rule);
        baseline = JsonSerializer.Serialize(Data());
        initializing = false;
        add.Click += (_, _) => { Append(default); Changed(); };
        preview.Click += async (_, _) => await Perform(false);
        save.Click += async (_, _) => await Perform(true);
        close.Click += (_, _) => {
            if (!Dirty()) dialog.Hide();
            else confirmation.Visibility = Visibility.Visible;
        };
        keepEditing.Click += (_, _) => confirmation.Visibility = Visibility.Collapsed;
        discard.Click += (_, _) => { allowDiscard = true; dialog.Hide(); };
        dialog.Closing += (_, args) => {
            args.Cancel = busy || (!allowDiscard && Dirty());
            if (args.Cancel && !busy) confirmation.Visibility = Visibility.Visible;
        };
        Refresh();
        var showing = dialog.ShowAsync();
        baseline = JsonSerializer.Serialize(Data());
        Refresh();
        opened?.Invoke(dialog);
        await showing;
    }

    async Task CaptureAgentRules(Action<bool, string> check, Action? capture)
    {
        using var fixture = JsonDocument.Parse("""
            { "rules": [
                { "enabled": true, "field": "subject", "comparison": "contains", "value": "合同", "action": "move", "destination": "合同" },
                { "enabled": true, "field": "sender", "comparison": "contains", "value": "example.invalid", "action": "reply", "tone": "简明、礼貌", "remind": true }
            ] }
            """);
        ContentDialog? opened = null;
        var dialogTask = ShowAgentRules(fixture.RootElement, dialog => opened = dialog);
        try {
            for (var attempt = 0; opened == null && !dialogTask.IsCompleted && attempt < 30; attempt++) await Task.Delay(50);
            if (dialogTask.IsFaulted) await dialogTask;
            check(opened != null, "Incoming mail rules opens in the packaged UI");
            await Task.Delay(350);
            opened?.UpdateLayout();
            if (opened?.Content is Grid content && content.Children[1] is Grid rulesBody &&
                rulesBody.Children[0] is ScrollViewer { Content: StackPanel rows } && content.Children[5] is Grid footer &&
                footer.Children[1] is StackPanel controls && controls.Children[1] is Button save) {
                check(rows.Children.Count == 2, "Incoming rules render both inline editors");
                check(!save.IsEnabled, "Incoming rules leave Save disabled until an edit");
                capture?.Invoke();
                check(footer.Visibility == Visibility.Visible && footer.ActualHeight > 0 &&
                    ReferenceEquals(footer.Parent, content),
                    "Incoming rules keep the action footer mounted in the dialog");
            } else check(false, "Incoming rules layout has inline rows and a fixed action footer");
        } finally {
            if (opened == null && !dialogTask.IsCompleted) await Task.WhenAny(dialogTask, Task.Delay(1000));
            if (opened != null && !dialogTask.IsCompleted) {
                try { opened.Hide(); }
                catch (ArgumentException) { }
            }
        }
        if (opened != null || dialogTask.IsCompleted) await dialogTask;
    }

    RuleEditor BuildAgentRuleEditor(JsonElement rule, Action changed)
    {
        static ComboBox Choice(string name, string[] keys, Func<string, string> label, string value, int fallback)
        {
            var choice = new ComboBox { VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(choice, name);
            foreach (var key in keys) choice.Items.Add(label(key));
            var index = Array.IndexOf(keys, value);
            choice.SelectedIndex = index < 0 ? fallback : index;
            return choice;
        }
        static Button IconButton(Symbol symbol, string label)
        {
            var button = new Button { Content = ButtonLabel(symbol, label), MinWidth = 34, MinHeight = 32, Padding = new Thickness(6) };
            ToolTipService.SetToolTip(button, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
            return button;
        }
        static TextBox Input(string label, string value)
        {
            var field = new TextBox { PlaceholderText = label, Text = value, MaxLength = 4000, VerticalAlignment = VerticalAlignment.Center };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(field, label);
            return field;
        }
        bool Flag(string name, bool fallback) => rule.ValueKind == JsonValueKind.Object && rule.TryGetProperty(name, out var flag)
            ? flag.ValueKind == JsonValueKind.True : fallback;
        var actionLabel = AT("执行", "Action", "Acción");
        var action = Choice(actionLabel, AgentRuleActions, RuleAction, JsonText(rule, "action"), 0);
        var whenLabel = AT("当", "When", "Cuando");
        var field = Choice(whenLabel, AgentRuleFields, RuleField, JsonText(rule, "field"), 1);
        var compare = Choice(AT("匹配方式", "Match type", "Tipo de coincidencia"), AgentRuleComparisons, RuleComparison, JsonText(rule, "comparison"), 1);
        var value = Input(AT("匹配内容", "Match text", "Texto a buscar"), JsonText(rule, "value"));
        var destination = Input("", JsonText(rule, "destination"));
        var tone = Input(AT("语气（选填）", "Tone (optional)", "Tono (opcional)"), JsonText(rule, "tone"));
        var instructions = Input(AT("回复要求（选填）", "Reply instructions (optional)", "Instrucciones (opcionales)"), JsonText(rule, "instructions"));
        instructions.AcceptsReturn = true;
        instructions.TextWrapping = TextWrapping.Wrap;
        instructions.MaxHeight = 90;
        var replyModes = new[] { "ai", "custom", "eml" };
        var replyMode = Choice(AT("回复方式", "Reply mode", "Modo de respuesta"), replyModes,
            key => key == "custom" ? AT("自定义回复", "Custom reply", "Respuesta personalizada")
                : key == "eml" ? AT("导入 EML", "Import EML", "Importar EML")
                : AT("AI 生成", "Generate with AI", "Generar con IA"), JsonText(rule, "reply_mode"), 0);
        var replyEmlPath = Input(AT("EML 邮件模板", "EML email template", "Plantilla de correo EML"), JsonText(rule, "reply_eml_path"));
        replyEmlPath.IsReadOnly = true;
        var importEml = new Button { Content = AT("选择 EML…", "Choose EML…", "Elegir EML…") };
        var replyEml = Stack(replyEmlPath, importEml, Note(AT("使用导入邮件的正文和附件，不调用 AI；收件人仍为来信的回复地址。", "Use the imported email's body and attachments without AI; replies still go to the incoming message's reply address.", "Usa cuerpo y adjuntos del correo importado sin IA; la respuesta se envía a la dirección de respuesta del mensaje entrante.")));
        importEml.Click += async (_, _) => {
            var picker = new Windows.Storage.Pickers.FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add(".eml");
            var file = await picker.PickSingleFileAsync();
            if (file != null) { replyEmlPath.Text = file.Path; changed(); }
        };
        var replyBody = Input(AT("回复正文", "Reply body", "Cuerpo de la respuesta"), JsonText(rule, "reply_body"));
        replyBody.AcceptsReturn = true;
        replyBody.TextWrapping = TextWrapping.Wrap;
        replyBody.MinHeight = 76;
        replyBody.MaxHeight = 150;
        replyBody.MaxLength = 16000;
        var enabled = new CheckBox { Content = AT("启用", "Enabled", "Activada"), IsChecked = Flag("enabled", true) };
        var remind = new CheckBox { Content = AT("自动回复前提醒", "Notify before automatically replying", "Avisar antes de responder"), IsChecked = Flag("remind", true) };
        var all = new CheckBox { Content = AT("自动回复所有邮件", "Automatically reply to all mail", "Responder a todos los correos"),
            IsChecked = JsonText(rule, "action") == "reply" && value.Text.Length == 0 };
        var up = IconButton(Symbol.Up, AT("上移", "Move up", "Subir"));
        var down = IconButton(Symbol.Up, AT("下移", "Move down", "Bajar"));
        if (down.Content is StackPanel downLabel && downLabel.Children[0] is SymbolIcon downIcon) {
            downIcon.RenderTransform = new Microsoft.UI.Xaml.Media.RotateTransform { Angle = 180 };
            downIcon.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        }
        var delete = IconButton(Symbol.Delete, AT("删除", "Delete", "Eliminar"));
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(enabled);
        var controls = Row(up, down, delete);
        Grid.SetColumn(controls, 1); header.Children.Add(controls);
        var browse = new Button { Content = AT("浏览…", "Browse…", "Examinar…") };
        browse.Click += async (_, _) => {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null) destination.Text = folder.Path;
        };
        var target = new Grid { ColumnSpacing = 8 };
        target.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        target.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        target.Children.Add(destination);
        Grid.SetColumn(browse, 1); target.Children.Add(browse);
        var conditions = new Grid { ColumnSpacing = 8 };
        for (var index = 0; index < 3; index++) conditions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        conditions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        conditions.Children.Add(new TextBlock { Text = whenLabel, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(field, 1); conditions.Children.Add(field);
        Grid.SetColumn(compare, 2); conditions.Children.Add(compare);
        Grid.SetColumn(value, 3); conditions.Children.Add(value);
        var respondent = Stack(replyMode, tone, instructions, replyBody, replyEml, remind);
        var execution = Row(new TextBlock { Text = actionLabel, VerticalAlignment = VerticalAlignment.Center }, action);
        string ActionKey() => AgentRuleActions[action.SelectedIndex];
        bool CustomReply() => ActionKey() == "reply" && replyMode.SelectedIndex == 1;
        bool EmlReply() => ActionKey() == "reply" && replyMode.SelectedIndex == 2;
        void RefreshForm()
        {
            var key = ActionKey();
            tone.Visibility = instructions.Visibility = CustomReply() || EmlReply() ? Visibility.Collapsed : Visibility.Visible;
            replyBody.Visibility = CustomReply() ? Visibility.Visible : Visibility.Collapsed;
            replyEml.Visibility = EmlReply() ? Visibility.Visible : Visibility.Collapsed;
            all.Visibility = respondent.Visibility = key == "reply" ? Visibility.Visible : Visibility.Collapsed;
            conditions.Visibility = key == "reply" && all.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            target.Visibility = key is "move" or "save" or "attachments" ? Visibility.Visible : Visibility.Collapsed;
            browse.Visibility = key is "save" or "attachments" ? Visibility.Visible : Visibility.Collapsed;
            destination.PlaceholderText = key == "move" ? AT("邮箱文件夹", "Mail folder", "Carpeta de correo") :
                AT("保存位置", "Save location", "Ubicación");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(destination, destination.PlaceholderText);
        }
        void UpdateForm()
        {
            RefreshForm();
            changed();
        }
        RefreshForm();
        action.SelectionChanged += (_, _) => UpdateForm();
        replyMode.SelectionChanged += (_, _) => UpdateForm();
        all.Checked += (_, _) => UpdateForm(); all.Unchecked += (_, _) => UpdateForm();
        enabled.Checked += (_, _) => changed(); enabled.Unchecked += (_, _) => changed();
        remind.Checked += (_, _) => changed(); remind.Unchecked += (_, _) => changed();
        field.SelectionChanged += (_, _) => changed(); compare.SelectionChanged += (_, _) => changed();
        foreach (var text in new[] { value, destination, tone, instructions, replyBody, replyEmlPath }) text.TextChanged += (_, _) => changed();
        object Data() => new {
            enabled = enabled.IsChecked == true,
            field = AgentRuleFields[field.SelectedIndex], comparison = AgentRuleComparisons[compare.SelectedIndex],
            action = ActionKey(), value = ActionKey() == "reply" && all.IsChecked == true ? "" : value.Text.Trim(),
            destination = destination.Text.Trim(), tone = tone.Text.Trim(), instructions = instructions.Text.Trim(),
            reply_mode = ActionKey() == "reply" ? replyModes[replyMode.SelectedIndex] : "ai", reply_body = CustomReply() ? replyBody.Text : "",
            reply_eml_path = EmlReply() ? replyEmlPath.Text : "",
            remind = remind.IsChecked == true
        };
        bool Valid() => (conditions.Visibility == Visibility.Collapsed || !string.IsNullOrWhiteSpace(value.Text))
            && (target.Visibility == Visibility.Collapsed || !string.IsNullOrWhiteSpace(destination.Text))
            && (!CustomReply() || !string.IsNullOrWhiteSpace(replyBody.Text))
            && (!EmlReply() || !string.IsNullOrWhiteSpace(replyEmlPath.Text));
        void Saved(JsonElement saved) {
            var snapshot = JsonText(saved, "reply_eml_path");
            if (EmlReply() && snapshot.Length > 0) replyEmlPath.Text = snapshot;
        }
        return new RuleEditor(Card(Stack(header, execution, all, conditions, respondent, target), 10), Data, Valid, up, down, delete, Saved);
    }
}
