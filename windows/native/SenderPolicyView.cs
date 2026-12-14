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
    readonly ContentControl senderPolicyBody = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox senderPolicyMode = new() { Header = L.T("名单模式"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ToggleSwitch senderPolicySpam = new() { Header = L.T("不总结垃圾邮件（部分邮箱可能不支持）"), OnContent = "", OffContent = "" };
    readonly CheckBox senderPolicyOriginalReport = new() { Content = L.T("被屏蔽的邮件使用原文作为报告") };
    readonly TextBlock senderPolicyExplanation = Note("");
    readonly TextBlock senderPolicyStatus = Note("");
    readonly StackPanel senderPolicyAddresses = new() { Spacing = 4 };
    readonly StackPanel senderPolicySpamFolders = new() { Spacing = 4 };
    readonly StackPanel senderPolicyRecords = new() { Spacing = 8 };
    readonly SenderPolicyDisclosure senderPolicyRecordDisclosure = new();
    readonly HashSet<string> senderPolicyAddressSelection = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> senderPolicyRecordSelection = new(StringComparer.Ordinal);
    readonly HashSet<string> senderPolicySpamFolderSelection = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> senderPolicySpamFolderEnabled = new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> senderPolicyAddressValues = new();
    readonly List<string> senderPolicySpamFolderValues = new();
    static readonly string[] DefaultSpamFolders = { "Spam", "Junk", "Junk Email", "Junk E-mail", "[Gmail]/Spam", "垃圾邮件", "垃圾箱" };
    JsonElement senderPolicySnapshot;
    bool senderPolicyBusy, senderPolicyLoaded;

    Border BuildSenderPolicy()
    {
        senderPolicyMode.Items.Add(L.T("黑名单"));
        senderPolicyMode.Items.Add(L.T("白名单"));
        senderPolicyMode.SelectedIndex = 0;
        senderPolicyMode.FontFamily = senderPolicySpam.FontFamily = senderPolicyOriginalReport.FontFamily = MailTypography.Font;
        senderPolicyMode.SelectionChanged += (_, _) => RefreshSenderPolicyLanguage();
        senderPolicyRecordDisclosure.DisclosureContent = Stack(
            Note(L.T("这里只保存本地跳过记录；删除记录不会删除邮箱服务器上的邮件。")),
            Row(Action(L.T("全选记录"), () => {
                foreach (var record in PolicyRows("records")) senderPolicyRecordSelection.Add(PolicyText(record, "id"));
                RenderSenderPolicyRecords(); return Task.CompletedTask;
            }), Action(L.T("取消选择"), () => {
                senderPolicyRecordSelection.Clear(); RenderSenderPolicyRecords(); return Task.CompletedTask;
            })),
            Row(Action(L.T("总结选中邮件"), () => RunSenderPolicy(() => SummarizeSenderPolicyRecords(senderPolicyRecordSelection.ToArray()))),
                Action(L.T("删除选中记录"), () => RunSenderPolicy(() => DeleteSenderPolicyRecords(senderPolicyRecordSelection.ToArray())))),
            senderPolicyRecords);
        var content = Stack(Heading(L.T("屏蔽邮件")),
            Note(L.T("此设置适用于所有已配置邮箱。黑名单跳过名单内的发件人；白名单只总结名单内的发件人。")),
            senderPolicyMode, senderPolicyExplanation, senderPolicySpam,
            Note(L.T("仅依据邮箱服务商的垃圾邮件标记或下方文件夹名称；不会凭主题或正文猜测。")),
            senderPolicyOriginalReport,
            Note(L.T("开启此项，将被屏蔽邮件的原文放在“邮件报告”中，更方便管理，不调用AI。")),
            Heading(L.T("垃圾邮件文件夹")), senderPolicySpamFolders,
            Note(L.T("开启上方选项后，按完整文件夹名称、不区分大小写匹配；规则对所有已添加邮箱生效。普通文件夹同名也会被跳过，请移除以避免误判。")),
            Row(Action(L.T("添加邮箱文件夹"), AddSenderPolicySpamFolder),
                Action(L.T("批量删除"), () => RunSenderPolicy(RemoveSenderPolicySpamFolders)),
                Action(L.T("恢复默认"), RestoreSenderPolicySpamFolders)),
            Heading(L.T("名单中的邮箱地址")), senderPolicyAddresses,
            Row(Action(L.T("添加地址"), () => RunSenderPolicy(AddSenderPolicyAddress)),
                Action(L.T("从发件人中批量选择"), () => RunSenderPolicy(ChooseSenderPolicyAddresses))),
            Row(Action(L.T("移除选中地址"), () => RunSenderPolicy(async () => {
                senderPolicyAddressValues.RemoveAll(address => senderPolicyAddressSelection.Contains(address));
                await SaveSenderPolicy();
            }))),
            Action(L.T("刷新屏蔽记录"), () => RunSenderPolicy(LoadSenderPolicy)),
            senderPolicyRecordDisclosure, senderPolicyStatus);
        senderPolicyBody.Content = content;
        return Card(senderPolicyBody);
    }

    static string PolicyText(JsonElement value, string key)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var field) ? field.ToString() : "";

    IEnumerable<JsonElement> PolicyRows(string key)
        => senderPolicySnapshot.ValueKind == JsonValueKind.Object && senderPolicySnapshot.TryGetProperty(key, out var rows) && rows.ValueKind == JsonValueKind.Array
            ? rows.EnumerateArray().ToArray() : Array.Empty<JsonElement>();

    void RefreshSenderPolicyLanguage()
    {
        senderPolicyExplanation.Text = L.T(senderPolicyMode.SelectedIndex == 1
            ? "白名单：只有名单中的发件人会自动总结。空白名单会跳过所有发件人。"
            : "黑名单：名单中的发件人不自动总结，其他发件人照常处理。");
        if (senderPolicyLoaded) RenderSenderPolicyRecords();
    }

    async Task RunSenderPolicy(Func<Task> action)
    {
        if (senderPolicyBusy || exitRequested) return;
        senderPolicyBusy = true; senderPolicyBody.IsEnabled = false; senderPolicyStatus.Text = L.T("正在处理…");
        try { senderPolicyStatus.Text = ""; await action(); }
        catch (Exception error) {
            if (!exitRequested) {
                senderPolicyStatus.Text = L.T(error.Message);
                PresentError(error.Message);
            }
        }
        finally { senderPolicyBusy = false; if (!exitRequested) senderPolicyBody.IsEnabled = true; }
    }

    async Task LoadSenderPolicy()
    {
        var result = await bridge.Call("policy_status");
        if (exitRequested) return;
        if (senderPolicyLoaded && SettingsDirty("mail") && !loadingSettingsDrafts) { senderPolicySnapshot = result.Clone(); RenderSenderPolicyRecords(); }
        else SetSenderPolicy(result);
    }

    void SetSenderPolicy(JsonElement result)
    {
        senderPolicySnapshot = result.Clone();
        var policy = result.TryGetProperty("policy", out var nested) ? nested : result.TryGetProperty("mail_policy", out nested) ? nested : result;
        senderPolicyMode.SelectedIndex = PolicyText(policy, "mode") == "whitelist" ? 1 : 0;
        senderPolicySpam.IsOn = policy.TryGetProperty("skip_spam", out var skip) && skip.ValueKind == JsonValueKind.True;
        senderPolicyOriginalReport.IsChecked = policy.TryGetProperty("save_blocked_original", out var originalReport) && originalReport.ValueKind == JsonValueKind.True;
        senderPolicyAddressValues.Clear();
        if (policy.TryGetProperty("addresses", out var addresses) && addresses.ValueKind == JsonValueKind.Array)
            senderPolicyAddressValues.AddRange(addresses.EnumerateArray().Select(item => item.GetString() ?? "").Where(item => item.Length > 0));
        senderPolicySpamFolderValues.Clear();
        senderPolicySpamFolderEnabled.Clear();
        var hasActiveSpamFolders = policy.TryGetProperty("spam_folders", out var spamFolders) && spamFolders.ValueKind == JsonValueKind.Array;
        var activeSpamFolders = hasActiveSpamFolders
            ? spamFolders.EnumerateArray().Select(item => item.GetString() ?? "").Where(item => item.Length > 0).ToArray()
            : Array.Empty<string>();
        senderPolicySpamFolderEnabled.UnionWith(activeSpamFolders);
        if (policy.TryGetProperty("spam_folder_options", out var spamFolderOptions) && spamFolderOptions.ValueKind == JsonValueKind.Array)
            senderPolicySpamFolderValues.AddRange(spamFolderOptions.EnumerateArray().Select(item => item.GetString() ?? "").Where(item => item.Length > 0));
        else {
            senderPolicySpamFolderValues.AddRange(hasActiveSpamFolders ? activeSpamFolders : DefaultSpamFolders);
            if (!hasActiveSpamFolders) senderPolicySpamFolderEnabled.UnionWith(DefaultSpamFolders);
        }
        senderPolicyLoaded = true;
        RenderSenderPolicyAddresses(); RenderSenderPolicySpamFolders(); RefreshSenderPolicyLanguage();
    }

    void RenderSenderPolicyAddresses()
    {
        senderPolicyAddresses.Children.Clear();
        senderPolicyAddressSelection.IntersectWith(senderPolicyAddressValues);
        foreach (var address in senderPolicyAddressValues) {
            var item = new CheckBox { Content = address, IsChecked = senderPolicyAddressSelection.Contains(address), FontFamily = MailTypography.Font };
            item.Checked += (_, _) => senderPolicyAddressSelection.Add(address);
            item.Unchecked += (_, _) => senderPolicyAddressSelection.Remove(address);
            senderPolicyAddresses.Children.Add(item);
        }
        if (senderPolicyAddressValues.Count == 0) senderPolicyAddresses.Children.Add(Note(L.T("名单为空。")));
    }

    Task SaveSenderPolicy()
    {
        RenderSenderPolicyAddresses(); RenderSenderPolicySpamFolders(); RefreshSettingsDirty();
        senderPolicyStatus.Text = L.T("名单修改尚未保存，请使用本页底部的保存按钮。");
        return Task.CompletedTask;
    }

    void RenderSenderPolicySpamFolders()
    {
        senderPolicySpamFolders.Children.Clear();
        senderPolicySpamFolderSelection.IntersectWith(senderPolicySpamFolderValues);
        senderPolicySpamFolderEnabled.IntersectWith(senderPolicySpamFolderValues);
        foreach (var folder in senderPolicySpamFolderValues) {
            var enabled = new CheckBox { Content = folder, IsChecked = senderPolicySpamFolderEnabled.Contains(folder), FontFamily = MailTypography.Font };
            enabled.Checked += (_, _) => { senderPolicySpamFolderEnabled.Add(folder); RefreshSettingsDirty(); };
            enabled.Unchecked += (_, _) => { senderPolicySpamFolderEnabled.Remove(folder); RefreshSettingsDirty(); };
            senderPolicySpamFolders.Children.Add(Row(enabled,
                Action(L.T("移除"), () => RunSenderPolicy(() => RemoveSenderPolicySpamFolder(folder)))));
        }
        if (senderPolicySpamFolderValues.Count == 0) senderPolicySpamFolders.Children.Add(Note(L.T("还没有添加垃圾邮件文件夹。")));
    }

    async Task AddSenderPolicySpamFolder()
    {
        var input = new TextBox { Header = L.T("邮箱文件夹名称"), PlaceholderText = "Spam", FontFamily = MailTypography.Font, MinWidth = 320 };
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("添加邮箱文件夹"), Content = input,
            PrimaryButtonText = L.T("添加"), CloseButtonText = L.T("取消"), DefaultButton = ContentDialogButton.Primary };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var folder = input.Text.Trim();
        if (folder.Length == 0 || folder.Length > 255 || folder.Any(char.IsControl))
            throw new InvalidOperationException(L.T("垃圾邮件文件夹名称无效。"));
        if (!senderPolicySpamFolderValues.Contains(folder, StringComparer.OrdinalIgnoreCase)) {
            senderPolicySpamFolderValues.Add(folder);
            senderPolicySpamFolderEnabled.Add(folder);
        }
        await SaveSenderPolicy();
    }

    async Task RemoveSenderPolicySpamFolder(string folder)
    {
        senderPolicySpamFolderValues.RemoveAll(item => string.Equals(item, folder, StringComparison.OrdinalIgnoreCase));
        senderPolicySpamFolderEnabled.Remove(folder);
        senderPolicySpamFolderSelection.Remove(folder);
        await SaveSenderPolicy();
    }

    async Task RemoveSenderPolicySpamFolders()
    {
        if (senderPolicySpamFolderValues.Count == 0) return;
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var choices = new StackPanel { Spacing = 4 };
        foreach (var folder in senderPolicySpamFolderValues) {
            var item = new CheckBox { Content = folder, FontFamily = MailTypography.Font };
            item.Checked += (_, _) => selected.Add(folder);
            item.Unchecked += (_, _) => selected.Remove(folder);
            choices.Children.Add(item);
        }
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("批量删除邮箱文件夹"),
            Content = new ScrollViewer { Content = choices, MaxHeight = 360, MinWidth = 340 },
            PrimaryButtonText = L.T("删除所选文件夹"), CloseButtonText = L.T("取消"), DefaultButton = ContentDialogButton.Close };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary || selected.Count == 0) return;
        senderPolicySpamFolderValues.RemoveAll(folder => selected.Contains(folder));
        senderPolicySpamFolderEnabled.ExceptWith(selected);
        senderPolicySpamFolderSelection.Clear();
        await SaveSenderPolicy();
    }

    Task RestoreSenderPolicySpamFolders()
    {
        senderPolicySpamFolderValues.Clear(); senderPolicySpamFolderValues.AddRange(DefaultSpamFolders);
        senderPolicySpamFolderEnabled.Clear(); senderPolicySpamFolderEnabled.UnionWith(DefaultSpamFolders);
        senderPolicySpamFolderSelection.Clear();
        return SaveSenderPolicy();
    }

    async Task AddSenderPolicyAddress()
    {
        var input = new TextBox { Header = L.T("发件人邮箱地址"), PlaceholderText = "name@example.com", FontFamily = MailTypography.Font, MinWidth = 320 };
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("添加地址"), Content = input,
            PrimaryButtonText = L.T("添加"), CloseButtonText = L.T("取消"), DefaultButton = ContentDialogButton.Primary };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var address = input.Text.Trim();
        if (address.Length == 0) throw new InvalidOperationException(L.T("请输入邮箱地址。"));
        var added = !senderPolicyAddressValues.Contains(address, StringComparer.OrdinalIgnoreCase);
        if (added) senderPolicyAddressValues.Add(address);
        try { await SaveSenderPolicy(); }
        catch { if (added) senderPolicyAddressValues.Remove(address); throw; }
    }

    async Task ChooseSenderPolicyAddresses()
    {
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in new[] { "known_senders", "senders" })
            foreach (var item in PolicyRows(field)) {
                var address = item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : PolicyText(item, "address");
                if (address.Length == 0) address = PolicyText(item, "sender");
                if (address.Length > 0) candidates.Add(address);
            }
        foreach (var record in PolicyRows("records")) {
            var address = PolicyText(record, "sender_address");
            if (address.Length == 0) address = PolicyText(record, "sender");
            if (address.Length > 0) candidates.Add(address);
        }
        var choices = new StackPanel { Spacing = 4 };
        foreach (var address in candidates) {
            var item = new CheckBox { Content = address, FontFamily = MailTypography.Font };
            item.Checked += (_, _) => selected.Add(address);
            item.Unchecked += (_, _) => selected.Remove(address);
            choices.Children.Add(item);
        }
        if (choices.Children.Count == 0) choices.Children.Add(Note(L.T("还没有已知发件人，可以先手动添加地址。")));
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("从发件人中批量选择"),
            Content = new ScrollViewer { Content = choices, MaxHeight = 400, MinWidth = 360 },
            PrimaryButtonText = L.T("添加选中地址"), CloseButtonText = L.T("取消") };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        foreach (var address in selected)
            if (!senderPolicyAddressValues.Contains(address, StringComparer.OrdinalIgnoreCase)) senderPolicyAddressValues.Add(address);
        await SaveSenderPolicy();
    }

    void RenderSenderPolicyRecords()
    {
        senderPolicyRecords.Children.Clear();
        var records = PolicyRows("records").ToArray();
        senderPolicyRecordDisclosure.Header = L.Bootstrap($"已屏蔽 {records.Length} 封邮件",
            $"{records.Length} skipped emails", $"{records.Length} correos omitidos");
        senderPolicyRecordSelection.IntersectWith(records.Select(record => PolicyText(record, "id")));
        foreach (var group in records.GroupBy(record => {
            var address = PolicyText(record, "sender_address");
            return address.Length > 0 ? address : PolicyText(record, "sender");
        }, StringComparer.OrdinalIgnoreCase)) {
            var contents = new StackPanel { Spacing = 8 };
            foreach (var record in group) {
                var id = PolicyText(record, "id");
                var title = PolicyText(record, "subject");
                if (title.Length == 0) title = L.T("无主题");
                var selected = new CheckBox { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap },
                    IsChecked = senderPolicyRecordSelection.Contains(id), FontFamily = MailTypography.Font };
                selected.Checked += (_, _) => senderPolicyRecordSelection.Add(id);
                selected.Unchecked += (_, _) => senderPolicyRecordSelection.Remove(id);
                var reason = PolicyText(record, "reason");
                var reasonLabel = L.T(reason is "spam" or "junk" ? "垃圾邮件" : reason is "whitelist" or "not_whitelisted" ? "不在白名单" : reason == "blacklist" ? "命中黑名单" : reason);
                var state = PolicyText(record, "state");
                var stateLabel = L.T(state == "queued" ? "等待总结" : state == "processing" ? "正在总结" : state == "error" ? "总结失败，可重试" : "");
                contents.Children.Add(Stack(selected, Note(string.Join(" · ", new[] {
                    PolicyText(record, "received"), PolicyText(record, "account"), reasonLabel, stateLabel }.Where(value => value.Length > 0))),
                    Note(PolicyText(record, "last_error")),
                    Row(Action(L.T("总结此邮件"), () => RunSenderPolicy(() => SummarizeSenderPolicyRecords(new[] { id }))),
                        Action(L.T("删除此记录"), () => RunSenderPolicy(() => DeleteSenderPolicyRecords(new[] { id }))))));
            }
            senderPolicyRecords.Children.Add(new SenderPolicyDisclosure { Header = group.Key + " · " + L.T($"{group.Count()} 封邮件"),
                DisclosureContent = contents });
        }
        if (records.Length == 0) senderPolicyRecords.Children.Add(Note(L.T("还没有被跳过的邮件。")));
    }

    async Task DeleteSenderPolicyRecords(string[] ids)
    {
        if (ids.Length == 0) return;
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("删除本地跳过记录？"),
            Content = L.T("只删除选中的本地记录，不会删除邮箱服务器上的邮件。"),
            PrimaryButtonText = L.T("删除记录"), CloseButtonText = L.T("取消"), DefaultButton = ContentDialogButton.Close };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await bridge.Call("policy_remove_records", new { ids }); await LoadSenderPolicy();
    }

    async Task SummarizeSenderPolicyRecords(string[] ids)
    {
        if (ids.Length == 0) return;
        senderPolicyStatus.Text = L.T("正在总结选中邮件…");
        await bridge.Call("policy_summarize_records", new { ids });
        await LoadSenderPolicy(); await Refresh();
        senderPolicyStatus.Text = L.T(running ? "已加入总结队列。" : "已加入总结队列；开始监听后会处理。");
    }

    async Task SenderPolicySelfTest(Action<bool, string> check)
    {
        var original = await bridge.Call("policy_status");
        var originalPolicy = original.GetProperty("policy").Clone();
        try {
            check(senderPolicyMode.SelectedIndex == 0 && !senderPolicySpam.IsOn,
                "Sender policy defaults to an empty blocklist with spam skipping disabled");
            senderPolicyMode.SelectedIndex = 1;
            senderPolicySpam.IsOn = true;
            senderPolicyAddressValues.Add("allowed@example.invalid");
            senderPolicySpamFolderValues.Add("Custom Junk");
            senderPolicySpamFolderEnabled.Add("Custom Junk");
            await RestoreSenderPolicySpamFolders();
            check(senderPolicySpamFolderValues.SequenceEqual(DefaultSpamFolders),
                "Native spam-folder reset restores the built-in defaults without saving the page");
            senderPolicySpamFolderValues.Add("Custom Junk");
            senderPolicySpamFolderEnabled.Add("Custom Junk");
            var beforeDraft = (await bridge.Call("config")).GetRawText();
            await SaveSenderPolicy();
            check((await bridge.Call("config")).GetRawText() == beforeDraft, "Sender policy controls stage locally until the single mailbox-page Save");
            await SaveMail();
            var saved = await bridge.Call("config");
            check(saved.GetProperty("mail_policy").GetProperty("mode").GetString() == "whitelist" &&
                saved.GetProperty("mail_policy").GetProperty("skip_spam").GetBoolean() &&
                saved.GetProperty("mail_policy").GetProperty("addresses")[0].GetString() == "allowed@example.invalid" &&
                saved.GetProperty("mail_policy").GetProperty("spam_folders").EnumerateArray().Any(item => item.GetString() == "Custom Junk") &&
                saved.GetProperty("mail_policy").GetProperty("spam_folder_options").EnumerateArray().Any(item => item.GetString() == "Custom Junk"),
                "Native sender controls persist one global allowlist, spam option and custom junk-folder list through the bridge");
            check(senderPolicyExplanation.Text == L.T("白名单：只有名单中的发件人会自动总结。空白名单会跳过所有发件人。"),
                "Allowlist UI explains that an empty allowlist skips every sender");
            SetSenderPolicy(JsonSerializer.SerializeToElement(new {
                policy = originalPolicy,
                records = new[] {
                    new { id = "synthetic-a", sender = "blocked@example.invalid", subject = "Synthetic report A", received = "2026-10-20", reason = "blacklist", state = "blocked" },
                    new { id = "synthetic-b", sender = "blocked@example.invalid", subject = "Synthetic report B", received = "2026-10-20", reason = "spam", state = "queued" }
                }
            }));
            check(senderPolicyRecords.Children.Count == 1 && senderPolicyRecords.Children[0] is SenderPolicyDisclosure { IsExpanded: false },
                "Skipped records group by sender in a collapsed native disclosure");
            check(!senderPolicyRecordDisclosure.IsExpanded && senderPolicyRecordDisclosure.Header.ToString()!.Contains("2"),
                "All skipped history and bulk actions stay inside a collapsed disclosure with a live total");
            var group = (StackPanel)((SenderPolicyDisclosure)senderPolicyRecords.Children[0]).DisclosureContent;
            check(group.Children.Count == 2, "Expanded sender groups contain each skipped email");
            var first = (CheckBox)((StackPanel)group.Children[0]).Children[0];
            first.IsChecked = true;
            check(senderPolicyRecordSelection.Contains("synthetic-a"),
                "Record checkboxes track stable IDs for bulk local actions");
            senderPolicyRecordSelection.Add("synthetic-b");
            RenderSenderPolicyRecords();
            check(senderPolicyRecordSelection.Count == 2, "Record selections survive grouped list redraws");
        }
        finally {
            await bridge.Call("policy_save", originalPolicy);
            senderPolicyRecordSelection.Clear();
            senderPolicySpamFolderSelection.Clear();
            senderPolicySpamFolderEnabled.Clear();
            await LoadPageDraft("mail");
        }
    }
}
