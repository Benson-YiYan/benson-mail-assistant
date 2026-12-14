using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace BensonMail;

sealed partial class MainWindow
{
    readonly ComboBox codexModelChoice = new() { Header = AT("模型", "Model", "Modelo"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox codexEffortChoice = new() { Header = L.T("思考等级"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBlock codexModelsStatus = new() { TextWrapping = TextWrapping.Wrap };
    readonly Dictionary<string, string[]> codexModelEfforts = new();
    bool loadingCodexModels, updatingCodexChoices;
    void RefreshCodexChoiceLabels()
    {
        codexModelChoice.Header = AT("模型", "Model", "Modelo");
        codexEffortChoice.Header = AT("思考等级", "Reasoning effort", "Nivel de razonamiento");
        foreach (var item in codexModelChoice.Items.OfType<ComboBoxItem>()) {
            var id = item.Tag as string ?? "";
            if (id.Length == 0) item.Content = AT("使用 CLI 默认模型", "Use CLI default model", "Usar modelo predeterminado de CLI");
            else if (!codexModelEfforts.ContainsKey(id)) item.Content = id + " (" + AT("未验证", "Unverified", "Sin verificar") + ")";
        }
        foreach (var item in codexEffortChoice.Items.OfType<ComboBoxItem>()) {
            var id = item.Tag as string ?? "";
            if (id.Length == 0) item.Content = AT("工具默认", "Tool default", "Predeterminado");
            else if (!codexModelEfforts.TryGetValue(cliModel.Text, out var efforts) || !efforts.Contains(id)) item.Content = id + " (" + AT("未验证", "Unverified", "Sin verificar") + ")";
        }
        if (loadingCodexModels) codexModelsStatus.Text = AT("正在获取…", "Loading…", "Cargando…");
    }
    async Task RefreshCodexModels()
    {
        if (loadingCodexModels || exitRequested) return;
        loadingCodexModels = true;
        var requestedPath = codexPath.Text;
        codexModelsStatus.Text = AT("正在获取…", "Loading…", "Cargando…");
        try {
            var result = await bridge.Call("codex_models", new { codex_path = requestedPath });
            if (codexPath.Text != requestedPath) return;
            updatingCodexChoices = true;
            codexModelChoice.Items.Clear(); codexModelEfforts.Clear();
            codexModelChoice.Items.Add(new ComboBoxItem { Content = AT("使用 CLI 默认模型", "Use CLI default model", "Usar modelo predeterminado de CLI"), Tag = "" });
            foreach (var item in result.GetProperty("models").EnumerateArray()) {
                var id = item.GetProperty("id").GetString() ?? "";
                codexModelChoice.Items.Add(new ComboBoxItem { Content = item.GetProperty("name").GetString(), Tag = id });
                codexModelEfforts[id] = item.GetProperty("efforts").EnumerateArray().Select(e => e.GetString() ?? "").ToArray();
            }
            SyncCodexChoices(); codexModelsStatus.Text = "";
        } catch (Exception error) { codexModelsStatus.Text = error.Message; PresentError(error.Message); }
        finally { updatingCodexChoices = false; loadingCodexModels = false; if (codexPath.Text != requestedPath && provider.SelectedIndex == 1) _ = Guard(RefreshCodexModels); }
    }
    void SyncCodexChoices()
    {
        updatingCodexChoices = true;
        var selected = codexModelChoice.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cliModel.Text);
        if (selected == null) {
            selected = new ComboBoxItem { Content = cliModel.Text + " (" + AT("未验证", "Unverified", "Sin verificar") + ")", Tag = cliModel.Text };
            codexModelChoice.Items.Add(selected);
        }
        codexModelChoice.SelectedItem = selected;
        SyncCodexEfforts(); updatingCodexChoices = false;
    }
    void SyncCodexEfforts()
    {
        codexEffortChoice.Items.Clear();
        codexEffortChoice.Items.Add(new ComboBoxItem { Content = AT("工具默认", "Tool default", "Predeterminado"), Tag = "" });
        if (codexModelEfforts.TryGetValue(cliModel.Text, out var efforts))
            foreach (var effort in efforts) codexEffortChoice.Items.Add(new ComboBoxItem { Content = effort, Tag = effort });
        var selected = codexEffortChoice.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == cliReasoning.Text);
        if (selected == null) {
            selected = new ComboBoxItem { Content = cliReasoning.Text + " (" + AT("未验证", "Unverified", "Sin verificar") + ")", Tag = cliReasoning.Text };
            codexEffortChoice.Items.Add(selected);
        }
        codexEffortChoice.SelectedItem = selected;
    }
    readonly Grid generalPage = new();
    readonly Dictionary<string, string> pageBaselines = new();
    readonly Dictionary<string, TextBlock> pageDirtyLabels = new();
    readonly Dictionary<string, ContentControl> settingsPageHosts = new();
    readonly ToggleSwitch notificationsSetting = new() { Header = L.T("系统通知"), OnContent = L.T("开启"), OffContent = L.T("关闭") };
    readonly TextBox inputRate = new() { Header = L.T("每百万输入 Token 单价"), Text = "0" };
    readonly TextBox outputRate = new() { Header = L.T("每百万输出 Token 单价"), Text = "0" };
    readonly TextBox rateCurrency = new() { Header = L.T("币种"), Text = "USD", MaxLength = 3 };
    readonly ToggleSwitch chatEnterToSendSetting = new() { Header = L.T("按 Enter 发送，按 Shift+Enter 换行") };
    readonly TextBox summaryPrompt = new() {
        Header = L.T("总结提示词"), PlaceholderText = L.T("留空使用内置默认提示词"),
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, MaxHeight = 220
    };
    Button summaryPromptReset = null!;
    readonly TextBox cliModel = new() { Header = L.T("CLI 模型名"), PlaceholderText = L.T("留空使用工具默认设置") };
    readonly TextBox cliReasoning = new() { Header = L.T("思考等级"), PlaceholderText = "low / medium / high / xhigh" };
    readonly TextBox codexPath = new() { Header = L.T("Codex 启动器"), PlaceholderText = L.T("留空使用已保存的 Codex 启动器") };
    readonly ToggleSwitch agentAutoWeb = new() { Header = AT("自动联网搜索、读取网页", "Automatically search and read web pages", "Buscar y leer páginas web automáticamente"), IsOn = true };
    readonly Dictionary<string, CheckBox> agentApprovalChecks = new();
    UIElement AgentApprovalList()
    {
        var rows = Stack(Heading(AT("需审批的操作", "Actions requiring approval", "Acciones que requieren aprobación")));
        var list = new StackPanel();
        foreach (var (key, label) in new[] {
            ("send", AT("发送邮件", "Send email", "Enviar correo")),
            ("trash", AT("将邮箱原件移到垃圾箱", "Move mailbox originals to Trash", "Mover mensajes originales a la papelera")),
            ("report_trash", AT("将本地邮件报告移到回收站", "Move local reports to Recycle Bin", "Mover informes locales a la papelera de reciclaje")),
            ("report_grouping", AT("修改报告树", "Update report tree", "Actualizar árbol de informes")),
            ("workspace_save", AT("保存文件到工作区", "Save files to workspace", "Guardar archivos en el espacio de trabajo")),
            ("workspace_generate", AT("生成文件", "Generate file", "Generar archivo")),
            ("workspace_edit", AT("编辑工作区文件", "Edit workspace file", "Editar archivo")),
            ("workspace_create", AT("新建工作区文件夹", "Create workspace folder", "Crear carpeta")),
            ("workspace_rename", AT("移动或重命名工作区项目", "Move or rename workspace item", "Mover o renombrar elemento")),
            ("workspace_delete", AT("删除工作区项目", "Delete workspace item", "Eliminar elemento")),
            ("incoming_rule", AT("修改来信规则", "Update incoming rules", "Actualizar reglas")),
            ("app_setting", AT("修改设置", "Update settings", "Actualizar configuración")),
        }) {
            var box = new CheckBox { IsChecked = true, MinWidth = 24 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, label);
            box.Checked += (_, _) => RefreshSettingsDirty(); box.Unchecked += (_, _) => RefreshSettingsDirty();
            agentApprovalChecks.Add(key, box);
            var row = new Grid { Height = 32 };
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            box.HorizontalAlignment = HorizontalAlignment.Right; row.Children.Add(box); list.Children.Add(row);
        }
        rows.Children.Add(new ScrollViewer { Content = list, MaxHeight = 160 });
        return rows;
    }
    bool loadingSettingsDrafts;
    bool navigatingSettings;
    Func<ContentDialog, Task<ContentDialogResult>>? settingsLeaveFixture;
    int currentPageIndex;
    bool appliedQuietEnabled;
    string appliedQuietStart = "22:00", appliedQuietEnd = "08:00";

    static string PageKey(int index) => index == 1 ? "mail" : index == 2 ? "ai" : index == 3 ? "general" : "";
    Dictionary<string, object?> SettingsValues(string page)
    {
        if (page == "mail") return new() {
            ["mailboxes"] = MailboxDraftValues(), ["selected_mailbox_id"] = SelectedMailboxDraftId,
            ["seconds"] = interval.Text,
            ["mail_policy"] = new { mode = senderPolicyMode.SelectedIndex == 1 ? "whitelist" : "blacklist",
                addresses = senderPolicyAddressValues.ToArray(), skip_spam = senderPolicySpam.IsOn,
                save_blocked_original = senderPolicyOriginalReport.IsChecked == true,
                spam_folders = senderPolicySpamFolderValues.Where(senderPolicySpamFolderEnabled.Contains).ToArray(),
                spam_folder_options = senderPolicySpamFolderValues.ToArray() }
        };
        if (page == "ai") return new() {
            ["ai_provider"] = provider.SelectedIndex == 1 ? "codex" : provider.SelectedIndex == 2 ? "deepseek_harness" : "api",
            ["api_base"] = apiBase.Text, ["api_model"] = model.Text, ["key"] = apiKey.Password, ["harness_path"] = harnessPath.Text,
            ["codex_path"] = codexPath.Text, ["cli_model"] = cliModel.Text.Trim(), ["cli_reasoning_effort"] = cliReasoning.Text.Trim(),
            ["summary_prompt"] = summaryPrompt.Text,
            ["rates"] = new { input_per_million = inputRate.Text, output_per_million = outputRate.Text, currency = rateCurrency.Text },
            ["mail_agent_approvals"] = agentApprovalChecks.Where(pair => pair.Value.IsChecked != true).ToDictionary(pair => pair.Key, _ => false),
            ["mail_agent_auto_web"] = agentAutoWeb.IsOn,
            ["chat_enter_to_send"] = chatEnterToSendSetting.IsOn
        };
        return new() { ["output_dir"] = folder.Text, ["notifications_enabled"] = notificationsSetting.IsOn,
            ["quiet_hours"] = new { enabled = quietEnabled.IsOn, start = quietStart.Text, end = quietEnd.Text },
            ["autostart"] = startup.IsOn, ["ui_language"] = L.LanguageAt(languageChoice.SelectedIndex) };
    }
    bool SettingsDirty(string page) => page.Length > 0 && pageBaselines.TryGetValue(page, out var baseline) && baseline != JsonSerializer.Serialize(SettingsValues(page));
    void AcceptSettingsBaseline(string page)
    {
        pageBaselines[page] = JsonSerializer.Serialize(SettingsValues(page)); RefreshSettingsDirty();
    }
    void RefreshSettingsDirty()
    {
        if (loadingSettingsDrafts || changingLanguage) return;
        foreach (var pair in pageDirtyLabels) {
            pair.Value.Text = L.T("有未保存的设置");
            pair.Value.Visibility = SettingsDirty(pair.Key) ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    StackPanel SettingsSaveBar(string page, Button save, params UIElement[] extra)
    {
        var dirty = new TextBlock { Text = L.T("有未保存的设置"), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        pageDirtyLabels[page] = dirty;
        var row = Row(save, dirty); foreach (var child in extra) row.Children.Add(child); return row;
    }
    void BindSettingsDrafts()
    {
        codexModelChoice.SelectionChanged += (_, _) => {
            if (updatingCodexChoices || codexModelChoice.SelectedItem is not ComboBoxItem item) return;
            cliModel.Text = (string)item.Tag; cliReasoning.Text = "";
            updatingCodexChoices = true; SyncCodexEfforts(); updatingCodexChoices = false;
        };
        codexEffortChoice.SelectionChanged += (_, _) => {
            if (!updatingCodexChoices && codexEffortChoice.SelectedItem is ComboBoxItem item) cliReasoning.Text = (string)item.Tag;
        };
        foreach (var entry in new[] { ("mail", mailPage), ("ai", aiPage), ("general", generalPage) }) {
            var child = entry.Item2.Children[0]; entry.Item2.Children.Clear();
            var host = new ContentControl { Content = child, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };
            settingsPageHosts[entry.Item1] = host; entry.Item2.Children.Add(host);
        }

        foreach (var field in new[] { account, mailHost, mailPort, mailUsername, mailFolder, folder, interval, mailProxy.Host, mailProxy.Port,
            oauthClientId, oauthTenant, apiBase, model, summaryPrompt, harnessPath, codexPath, cliModel, cliReasoning,
            inputRate, outputRate, rateCurrency, quietStart, quietEnd }) field.TextChanged += (_, _) => RefreshSettingsDirty();
        mailSecret.PasswordChanged += (_, _) => RefreshSettingsDirty(); apiKey.PasswordChanged += (_, _) => RefreshSettingsDirty();
        foreach (var combo in new[] { mailProvider, mailSecurity, mailAuth, oauthModeChoice, mailProxy.Mode, provider, senderPolicyMode, languageChoice })
            combo.SelectionChanged += (_, _) => RefreshSettingsDirty();
        foreach (var toggle in new[] { startup, notificationsSetting, quietEnabled, senderPolicySpam, chatEnterToSendSetting, readAllMail, gmailAiConsent, agentAutoWeb }) toggle.Toggled += (_, _) => RefreshSettingsDirty();
        senderPolicyOriginalReport.Checked += (_, _) => RefreshSettingsDirty();
        senderPolicyOriginalReport.Unchecked += (_, _) => RefreshSettingsDirty();
    }
    async Task LoadPageDraft(string page)
    {
        loadingSettingsDrafts = true;
        try {
            var config = await bridge.Call("config");
            if (page == "mail") {
                await ReloadMailboxes(); ResetMailboxDrafts(); await LoadSenderPolicy();
                folder.Text = JsonText(config, "output_dir"); interval.Text = JsonText(config, "interval", "60"); mailSecret.Password = "";
            }
            else if (page == "ai") {
                provider.SelectedIndex = JsonText(config, "ai_provider") == "codex" ? 1 : JsonText(config, "ai_provider") == "deepseek_harness" ? 2 : 0;
                apiBase.Text = JsonText(config, "api_base"); model.Text = JsonText(config, "api_model"); harnessPath.Text = JsonText(config, "harness_path");
                summaryPrompt.Text = JsonText(config, "summary_prompt");
                codexPath.Text = ""; apiKey.Password = "";
                cliModel.Text = JsonText(config, "cli_model"); cliReasoning.Text = JsonText(config, "cli_reasoning_effort"); SyncCodexChoices();
                var hasApprovals = config.TryGetProperty("mail_agent_approvals", out var approvals) && approvals.ValueKind == JsonValueKind.Object;
                foreach (var pair in agentApprovalChecks) pair.Value.IsChecked = !hasApprovals || !approvals.TryGetProperty(pair.Key, out var check) || check.ValueKind != JsonValueKind.False;
                agentAutoWeb.IsOn = !config.TryGetProperty("mail_agent_auto_web", out var autoWeb) || autoWeb.ValueKind != JsonValueKind.False;
                chatEnterToSendSetting.IsOn = config.TryGetProperty("chat_enter_to_send", out var enterToSend) && enterToSend.ValueKind == JsonValueKind.True;
                var usage = await Assistant("usage");
                if (usage.TryGetProperty("rates", out var rates)) { inputRate.Text = JsonText(rates, "input_per_million", "0"); outputRate.Text = JsonText(rates, "output_per_million", "0"); rateCurrency.Text = JsonText(rates, "currency", "USD"); }
            }
            else {
                LoadNotificationPreferences(config); folder.Text = JsonText(config, "output_dir");
                startup.IsOn = config.TryGetProperty("autostart", out var auto) && auto.GetBoolean();
                changingLanguage = true; languageChoice.SelectedIndex = L.LanguageIndex(L.Code); changingLanguage = false;
            }
            AcceptSettingsBaseline(page);
        }
        finally { loadingSettingsDrafts = false; RefreshSettingsDirty(); }
    }
    async Task SaveSettingsPage(string page)
    {
        var host = settingsPageHosts[page];
        var resumeMonitoring = false;
        host.IsEnabled = false; navigation.IsEnabled = false;
        try {
            var values = SettingsValues(page);
            if (page == "general") {
                await bridge.Call("validate_settings_page", new { page, values });
                var code = L.LanguageAt(languageChoice.SelectedIndex);
                if (!await EnsureLanguage(code)) return;
            }
            var liveConfig = await bridge.Call("config");
            if (liveConfig.TryGetProperty("running", out var wasRunning) && wasRunning.GetBoolean()) {
                detail.Text = L.T("正在暂停监听…");
                await Call("pause");
                resumeMonitoring = true;
                running = false;
                RefreshServiceButtons();
            }
            await Call("save_settings_page", new { page, values });
            if (page == "general") await ChangeLanguage(values["ui_language"]?.ToString() ?? "en", persist: false);
            await LoadPageDraft(page);
            if (page == "mail") {
                var config = await bridge.Call("config");
                running = config.TryGetProperty("running", out var active) && active.GetBoolean();
                RefreshServiceButtons();
            }
            detail.Text = L.T("本页设置已保存。");
        }
        finally {
            if (resumeMonitoring) {
                detail.Text = L.T("正在恢复监听…");
                try {
                    await Call("start");
                    running = true; status.Text = L.T("运行中");
                    RefreshServiceButtons();
                } catch (Exception error) {
                    detail.Text = L.T(error.Message);
                    PresentError(error.Message);
                }
            }
            host.IsEnabled = true; navigation.IsEnabled = true;
        }
    }
    async Task<bool> ConfirmLeaveSettings(string page)
    {
        if (!SettingsDirty(page)) return true;
        if (testResult != null && settingsLeaveFixture == null) return true;
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("你有未保存的设置，确定要离开吗？"),
            Content = L.T("离开会放弃此页尚未保存的修改。"), PrimaryButtonText = L.T("放弃修改并离开"), CloseButtonText = L.T("继续编辑") };
        var answer = settingsLeaveFixture == null ? await dialog.ShowAsync() : await settingsLeaveFixture(dialog);
        if (answer != ContentDialogResult.Primary) return false;
        await LoadPageDraft(page); return true;
    }
    async Task NavigateSettings(int target)
    {
        if (navigatingSettings || target < 0 || target == currentPageIndex) return;
        navigatingSettings = true;
        try {
            if (!await ConfirmLeaveSettings(PageKey(currentPageIndex))) { SelectWorkspacePage(currentPageIndex); return; }
            currentPageIndex = target; ShowPage(target);
            if (target == 4) await RefreshAgent();
        }
        finally { navigatingSettings = false; }
    }
    async Task TestSavedSettings(string page)
    {
        if (page == "mail")
        {
            // Use the complete in-memory page draft. Testing must not force a
            // save, overwrite credentials, or alter the live monitor.
            var result = await Call("test_mail_draft", new { values = SettingsValues("mail") });
            if (result.ValueKind == JsonValueKind.Object) {
                if (result.TryGetProperty("status", out var status) && status.ValueKind == JsonValueKind.String)
                    detail.Text = L.T(status.GetString() ?? "");
                if (result.TryGetProperty("updated_secret", out var updated) && updated.ValueKind == JsonValueKind.String) {
                    var bundle = updated.GetString() ?? "";
                    mailSecret.Password = bundle;
                    if (mailboxDraftIndex >= 0 && mailboxDraftIndex < mailboxDrafts.Count) {
                        mailboxDrafts[mailboxDraftIndex]["secret"] = bundle;
                        mailboxDrafts[mailboxDraftIndex]["oauth_mode"] = "managed";
                        oauthModeChoice.SelectedIndex = 0;
                    }
                    RefreshSettingsDirty();
                }
            }
            return;
        }
        if (SettingsDirty(page)) throw new InvalidOperationException(L.T("请先保存此页设置，再测试连接。"));
        await Call("test_ai");
    }
    async Task SettingsPagesSelfTest(Action<bool, string> check)
    {
        await LoadPageDraft("ai");
        summaryPrompt.Text = "仅根据原邮件明确的信息整理待办。";
        RefreshSettingsDirty();
        check(SettingsDirty("ai") && pageDirtyLabels["ai"].Visibility == Visibility.Visible &&
              JsonSerializer.SerializeToElement(SettingsValues("ai")).GetProperty("summary_prompt").GetString() == "仅根据原邮件明确的信息整理待办。",
            "AI prompt edits are included in the unsaved page draft");
        await ResetSummaryPrompt();
        check(!SettingsDirty("ai") && pageDirtyLabels["ai"].Visibility == Visibility.Collapsed,
            "Restoring the default prompt clears the draft and unsaved marker");
        await LoadPageDraft("mail");
        check(senderPolicySpamFolderValues.SequenceEqual(DefaultSpamFolders) &&
              senderPolicySpamFolderEnabled.SetEquals(DefaultSpamFolders),
            "Built-in spam-folder names are displayed and enabled by default");
        var spamRow = senderPolicySpamFolders.Children.Count > 0 ? senderPolicySpamFolders.Children[0] as StackPanel : null;
        var spamToggle = spamRow != null && spamRow.Children.Count > 0 ? spamRow.Children[0] as CheckBox : null;
        if (spamToggle != null) {
            spamToggle.IsChecked = false;
            check(SettingsDirty("mail") && pageDirtyLabels["mail"].Visibility == Visibility.Visible &&
                  !senderPolicySpamFolderEnabled.Contains("Spam"),
                "Unchecking a spam-folder name marks the mail settings page dirty");
            spamToggle.IsChecked = true;
            check(!SettingsDirty("mail") && pageDirtyLabels["mail"].Visibility == Visibility.Collapsed &&
                  senderPolicySpamFolderEnabled.Contains("Spam"),
                "Restoring the spam-folder checkbox clears the unsaved state");
        } else check(false, "Spam-folder checkbox is mounted beside the per-row Remove button");
        if (mailboxDrafts.Count == 0) await CreateMailboxDraft();
        var before = await bridge.Call("config");
        var configPath = System.IO.Path.Combine(fixture!, "config.json");
        var savedBytes = System.IO.File.ReadAllBytes(configPath);
        account.Text = "staged-six@example.invalid";
        mailHost.Text = "imap.example.invalid";
        mailPort.Text = "993";
        mailUsername.Text = "staged-login";
        mailFolder.Text = "Archive";
        interval.Text = "77";
        mailSecret.Password = "synthetic-staged-secret";
        senderPolicyMode.SelectedIndex = 0;
        senderPolicySpam.IsOn = true;
        senderPolicyAddressValues.Add("staged-block@example.invalid");
        RefreshSettingsDirty();
        check(SettingsDirty("mail") && pageDirtyLabels["mail"].Visibility == Visibility.Visible,
            "Six mailbox edits and policy edits expose the page-wide unsaved indicator");
        check(System.IO.File.ReadAllBytes(configPath).SequenceEqual(savedBytes) && (await bridge.Call("config")).GetRawText() == before.GetRawText(),
            "Editing six native controls changes neither backend config nor persisted configuration before Save");
        await TestSavedSettings("mail");
        check(SettingsDirty("mail") && System.IO.File.ReadAllBytes(configPath).SequenceEqual(savedBytes),
            "Testing the selected staged mailbox uses the current draft without saving page settings or credentials");
        var promptSeen = false;
        settingsLeaveFixture = dialog => { promptSeen = dialog.Title?.ToString() == L.T("你有未保存的设置，确定要离开吗？"); return Task.FromResult(ContentDialogResult.None); };
        try { check(!await ConfirmLeaveSettings("mail") && promptSeen && SettingsDirty("mail"), "Cancelling the unsaved-settings prompt preserves all staged edits"); }
        finally { settingsLeaveFixture = null; }
        senderPolicySpamFolderEnabled.Remove("Spam");
        RenderSenderPolicySpamFolders(); RefreshSettingsDirty();
        await SaveSettingsPage("mail");
        var saved = await bridge.Call("config");
        check(saved.GetProperty("account").GetString() == "staged-six@example.invalid" && saved.GetProperty("username").GetString() == "staged-login" &&
            saved.GetProperty("mail_folder").GetString() == "Archive" && saved.GetProperty("interval").GetInt32() == 77 &&
            saved.GetProperty("mail_policy").GetProperty("skip_spam").GetBoolean() &&
            !saved.GetProperty("mail_policy").GetProperty("spam_folders").EnumerateArray().Any(item => item.GetString() == "Spam") &&
            saved.GetProperty("mail_policy").GetProperty("spam_folder_options").EnumerateArray().Any(item => item.GetString() == "Spam") &&
            !SettingsDirty("mail"),
            "The single page Save commits connection, credential, interval and enabled spam-folder state together and clears dirty state");
        await Task.Delay(150);
        check(!SettingsDirty("mail") && pageDirtyLabels["mail"].Visibility == Visibility.Collapsed,
            "Queued native field-change events keep the freshly saved mailbox page clean");
        var savedCount = saved.GetProperty("mailboxes").GetArrayLength();
        await CreateMailboxDraft(); await RemoveMailboxDraftForFixture();
        check((await bridge.Call("config")).GetProperty("mailboxes").GetArrayLength() == savedCount,
            "Mailbox list draft changes never invoke immediate select/add/remove/enable persistence");
        await LoadPageDraft("mail");
        foreach (var page in new[] { "mail", "ai", "general" }) check(pageDirtyLabels.ContainsKey(page), "One page-wide save/dirty footer is mounted for " + page);
    }
    Task ResetSummaryPrompt()
    {
        summaryPrompt.Text = "";
        RefreshSettingsDirty();
        return Task.CompletedTask;
    }
    Task RemoveMailboxDraftForFixture()
    {
        mailboxDrafts.RemoveAt(mailboxDraftIndex); mailboxDraftIndex = mailboxDrafts.Count - 1;
        RenderMailboxDraftNames(); if (mailboxDraftIndex >= 0) ShowMailboxDraft(mailboxDraftIndex); return Task.CompletedTask;
    }

}
