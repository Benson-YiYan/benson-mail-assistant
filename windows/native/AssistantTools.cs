using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BensonMail;

sealed partial class MainWindow
{
    readonly Button notificationToggle = new() { Content = L.T("暂停系统通知"), CornerRadius = new CornerRadius(4) };
    readonly ToggleSwitch quietEnabled = new() { Header = L.T("免打扰时间"), OnContent = L.T("开启"), OffContent = L.T("关闭") };
    readonly TextBox quietStart = new() { Header = L.T("开始时间"), Text = "22:00", PlaceholderText = "HH:mm", Width = 150 };
    readonly TextBox quietEnd = new() { Header = L.T("结束时间"), Text = "08:00", PlaceholderText = "HH:mm", Width = 150 };
    bool notificationsEnabled = true;

    Task<JsonElement> Assistant(string action, object? values = null)
    {
        var payload = JsonSerializer.SerializeToElement(values ?? new { });
        var data = new System.Collections.Generic.Dictionary<string, object?> { ["action"] = action };
        foreach (var property in payload.EnumerateObject()) data[property.Name] = property.Value;
        return bridge.Call("assistant_features", data);
    }
    static bool HistoryCandidateMatches(string query, string sender, string subject)
    {
        query = query.Trim();
        return query.Length == 0 ||
            sender.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            subject.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }
    static void SetHistoryCandidateSelection(IEnumerable<(long Uid, string Sender, string Subject)> candidates,
        System.Collections.Generic.HashSet<long> selectedUids, string query, bool selected)
    {
        foreach (var candidate in candidates) {
            if (!HistoryCandidateMatches(query, candidate.Sender, candidate.Subject)) continue;
            if (selected) selectedUids.Add(candidate.Uid);
            else selectedUids.Remove(candidate.Uid);
        }
    }
    static Grid HistoryDialogLayout(UIElement options, FrameworkElement filters, ScrollViewer candidates, FrameworkElement status, double width, double height)
    {
        // Only the candidate list takes the remaining height. Counts and errors must
        // never be pushed beneath the dialog buttons by long mail subjects.
        var panel = new Grid { Width = width, Height = height, RowSpacing = 10, MinWidth = 0 };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 0 });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var optionScroll = Scroll(options); optionScroll.MaxHeight = Math.Max(90, height * .45);
        optionScroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        candidates.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        candidates.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        candidates.MinHeight = 0;
        var statusScroll = Scroll(status); statusScroll.MaxHeight = Math.Max(60, height * .25);
        Grid.SetRow(optionScroll, 0); Grid.SetRow(filters, 1); Grid.SetRow(candidates, 2); Grid.SetRow(statusScroll, 3);
        panel.Children.Add(optionScroll); panel.Children.Add(filters); panel.Children.Add(candidates); panel.Children.Add(statusScroll);
        return panel;
    }
    static Grid HistoryColumns(params FrameworkElement[] controls)
    {
        var row = new Grid { ColumnSpacing = 8, MinWidth = 0 };
        for (var index = 0; index < controls.Length; index++) {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 0 });
            controls[index].MinWidth = 0; controls[index].HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(controls[index], index); row.Children.Add(controls[index]);
        }
        return row;
    }
    static Button HistorySelectionButton(string title) => new() {
        Content = new TextBlock { Text = L.T(title), TextWrapping = TextWrapping.Wrap },
        HorizontalContentAlignment = HorizontalAlignment.Center
    };
    static CheckBox HistoryPolicyControl() =>
        new() { Content = L.T("应用邮件屏蔽规则"), IsChecked = true };
    static object HistoryPreviewRequest(string start, string end, string mailboxId, bool applyMailPolicy) =>
        new { start, end, mailbox_id = mailboxId, apply_mail_policy = applyMailPolicy };
    static string JsonText(JsonElement item, string key, string fallback = "") =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) && value.ValueKind != JsonValueKind.Null ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : value.ToString() : fallback;
    void LoadNotificationPreferences(JsonElement config)
    {
        notificationsEnabled = !config.TryGetProperty("notifications_enabled", out var enabled) || enabled.GetBoolean();
        notificationsSetting.IsOn = notificationsEnabled;
        RefreshServiceButtons();
        if (config.TryGetProperty("quiet_hours", out var quiet)) {
            quietEnabled.IsOn = quiet.TryGetProperty("enabled", out var active) && active.GetBoolean();
            quietStart.Text = JsonText(quiet, "start", "22:00"); quietEnd.Text = JsonText(quiet, "end", "08:00");
            appliedQuietEnabled = quietEnabled.IsOn; appliedQuietStart = quietStart.Text; appliedQuietEnd = quietEnd.Text;
        }
    }
    async Task SaveNotificationPreferences(bool? enabled = null)
    {
        var wasDirty = SettingsDirty("general");
        await Call("save_notifications", new { notifications_enabled = enabled ?? notificationsEnabled,
            quiet_hours = new { enabled = appliedQuietEnabled, start = appliedQuietStart, end = appliedQuietEnd } });
        if (enabled.HasValue) notificationsEnabled = enabled.Value;
        if (!wasDirty) { notificationsSetting.IsOn = notificationsEnabled; AcceptSettingsBaseline("general"); }
        RefreshServiceButtons();
    }
    bool NativeNotificationsAllowed()
    {
        if (!notificationsEnabled) return false;
        if (!appliedQuietEnabled) return true;
        if (!TimeSpan.TryParseExact(appliedQuietStart, @"hh\:mm", CultureInfo.InvariantCulture, out var start) ||
            !TimeSpan.TryParseExact(appliedQuietEnd, @"hh\:mm", CultureInfo.InvariantCulture, out var end)) return true;
        var now = DateTime.Now.TimeOfDay;
        return start != end && !(start < end ? now >= start && now < end : now >= start || now < end);
    }
    Border NotificationSettingsCard() => Card(Stack(Heading(L.T("系统通知与免打扰")), notificationsSetting, quietEnabled,
        Row(quietStart, quietEnd), Note(L.T("使用电脑本地时间，可跨午夜。开始和结束相同表示全天免打扰；邮件仍会检查并保存报告，静默通知不会补发。"))));
    Border HistoryBackfillCard() => Card(Stack(Heading(L.T("历史邮件补总结")),
        Note(L.T("按日期补总结已有邮件；先查看数量，确认后才加入队列。会跳过已总结邮件。")),
        Action(L.T("补总结历史邮件"), BackfillHistory)));
    Border DiagnosticsCard() => Card(Stack(Heading(L.T("邮件工具")),
        Action(L.T("导出诊断包"), ExportDiagnostics),
        Note(L.T("诊断包仅包含脱敏的运行信息，不包含密钥、邮件正文或附件。"))));
    Border UsageSettingsCard() => Card(Stack(Heading(L.T("费用单价")),
        Note(L.T("以下是计算预估费用的单价，不是 Token 用量或限额。实际调用次数、Token 用量和费用请点击“查看用量记录”。")),
        inputRate, outputRate, rateCurrency, Note(L.T("价格仅在保存 AI 服务页后生效，并绑定当前基础地址和模型。")), Action(L.T("查看用量记录"), ShowUsage)));

    void AssistantToolsSelfTest(Action<bool, string> check)
    {
        var subjectOnly = HistoryCandidateMatches("budget", "alice@example.invalid", "Budget review");
        var senderOnly = HistoryCandidateMatches("BUDGET", "budget@example.invalid", "Quarterly update");
        var noMatch = HistoryCandidateMatches("budget", "alice@example.invalid", "Quarterly update");
        var defaultPolicy = HistoryPolicyControl();
        var bulkCandidates = new[] {
            (1L, "alice@example.invalid", "Budget review"),
            (2L, "bob@example.invalid", "Quarterly update"),
            (3L, "budget@example.invalid", "Other update")
        };
        var bulkSelection = new System.Collections.Generic.HashSet<long> { 2L };
        SetHistoryCandidateSelection(bulkCandidates, bulkSelection, "", true);
        var selectAllCandidates = bulkSelection.SetEquals(new long[] { 1, 2, 3 });
        SetHistoryCandidateSelection(bulkCandidates, bulkSelection, "", false);
        var selectNoneCandidates = bulkSelection.Count == 0;
        bulkSelection.Add(2L);
        SetHistoryCandidateSelection(bulkCandidates, bulkSelection, "budget", true);
        var currentSearchSelected = bulkSelection.SetEquals(new long[] { 1, 2, 3 });
        check(selectAllCandidates && selectNoneCandidates && currentSearchSelected,
            "History select all/none covers every candidate; current-search select adds matches and keeps hidden selections");
        var historyStatus = new TextBlock { Text = "待总结：6 / 6\n已总结：0\n按邮件屏蔽规则跳过：0", TextWrapping = TextWrapping.Wrap };
        var longMailRows = new StackPanel();
        for (var i = 0; i < 20; i++) longMailRows.Children.Add(new CheckBox {
            Content = new TextBlock { Text = "Long synthetic mail subject " + i + new string('X', 300), TextWrapping = TextWrapping.Wrap },
            HorizontalContentAlignment = HorizontalAlignment.Stretch, HorizontalAlignment = HorizontalAlignment.Stretch
        });
        var historyScroll = Scroll(longMailRows);
        var historyAll = HistorySelectionButton("全选");
        var historyNone = HistorySelectionButton("全不选");
        var historySearch = HistorySelectionButton("全选当前搜索结果");
        check(historyAll.Visibility == Visibility.Visible && historyNone.Visibility == Visibility.Visible && historySearch.Visibility == Visibility.Visible,
            "All history selection actions are visible when their parent row is shown");
        var historyFilters = HistoryColumns(historyAll, historyNone, historySearch);
        var historyLayout = HistoryDialogLayout(Stack(new TextBlock { Text = "Synthetic options" }), historyFilters, historyScroll, historyStatus, 620, 520);
        layout.Children.Add(historyLayout);
        Grid.SetRowSpan(historyLayout, Math.Max(1, layout.RowDefinitions.Count));
        try {
            foreach (var viewport in new[] { (Width: 620d, Height: 520d), (Width: 360d, Height: 400d) }) {
                historyLayout.Width = viewport.Width; historyLayout.Height = viewport.Height;
                layout.UpdateLayout();
                var footer = historyStatus.TransformToVisual(historyLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
                var filters = historyFilters.TransformToVisual(historyLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
                var list = historyScroll.TransformToVisual(historyLayout).TransformPoint(new Windows.Foundation.Point(0, 0));
                check(historyStatus.ActualHeight > 0 && footer.Y + historyStatus.ActualHeight <= historyLayout.ActualHeight + 1 &&
                    historyScroll.ActualHeight > 0 && historyScroll.ScrollableHeight > 0 &&
                    list.Y >= filters.Y + historyFilters.ActualHeight - 1 && historyFilters.ActualWidth <= viewport.Width + 1,
                    "History long mail list scrolls while selection buttons and full count footer remain visible at " + viewport.Width + "x" + viewport.Height);
            }
        }
        finally { layout.Children.Remove(historyLayout); }
        using var defaultPolicyRequest = JsonDocument.Parse(JsonSerializer.Serialize(
            HistoryPreviewRequest("2026-10-01", "2026-10-31", "fixture", defaultPolicy.IsChecked ?? false)));
        using var disabledPolicyRequest = JsonDocument.Parse(JsonSerializer.Serialize(
            HistoryPreviewRequest("2026-10-01", "2026-10-31", "fixture", false)));
        check(subjectOnly && senderOnly && !noMatch,
            "Historical search matches subject-only and sender-only terms and rejects non-matches");
        check(defaultPolicy.IsChecked == true &&
            defaultPolicyRequest.RootElement.GetProperty("apply_mail_policy").GetBoolean() &&
            !disabledPolicyRequest.RootElement.GetProperty("apply_mail_policy").GetBoolean(),
            "Historical preview policy defaults on and sends both enabled and disabled states");
        using (var usage = JsonDocument.Parse("{\"input_tokens\":3067,\"output_tokens\":627,\"estimated_cost\":null}")) {
            check(UsageNumber(usage.RootElement, "input_tokens") == "3,067" && UsageNumber(usage.RootElement, "output_tokens") == "627",
                "Usage displays separately labelled input and output counts with thousands separators");
            check(UsageCost(usage.RootElement) == L.T("未知"), "Missing cost is explicitly unknown and never inferred as free");
        }
        using (var usage = JsonDocument.Parse("{\"calls\":1,\"input_tokens\":0,\"output_tokens\":0,\"groups\":[{\"input_tokens\":null,\"output_tokens\":null}]}"))
            check(UsageNumber(usage.RootElement, "output_tokens") == L.T("未知"),
                "A provider without token usage remains unknown even when the aggregate backend sum is zero");
        using (var usage = JsonDocument.Parse("{\"provider\":\"fixture\",\"model\":\"fixture\",\"calls\":4,\"input_tokens\":3067,\"output_tokens\":627,\"actual_cost\":1.25,\"actual_currency\":\"USD\",\"actual_cost_calls\":1,\"estimated_cost\":2.5,\"currency\":\"CNY\",\"estimated_cost_calls\":2,\"unknown_cost_calls\":1}")) {
            var text = UsageGroupText(usage.RootElement);
            check(text.Contains(L.T("上游返回费用：") + "1.25 USD") && text.Contains(L.T("本地估算费用：") + "2.5 CNY") &&
                text.Contains(L.T("上游费用覆盖调用数：") + "1") && text.Contains(L.T("本地估算覆盖调用数：") + "2") &&
                text.Contains(L.T("费用未知的调用：") + "1") && !text.Contains("3.75"),
                "Provider cost and local estimate retain distinct currencies and coverage without being summed");
        }
        using (var balance = JsonDocument.Parse("{\"status\":\"ok\",\"provider\":\"fixture\",\"balances\":[{\"currency\":\"USD\",\"total_balance\":\"1234.5\",\"granted_balance\":\"0\",\"topped_up_balance\":\"1234.5\"}],\"checked_at\":\"fixture-time\"}"))
            check(UsageBalanceText(balance.RootElement).Contains(L.T("账户余额：") + "1,234.5 USD") &&
                UsageBalanceText(balance.RootElement).Contains("fixture-time"), "Manual balance renderer preserves currency, amount and check time without generating AI content");
        foreach (var status in new[] { "unsupported", "not_api", "error" }) {
            using var balance = JsonDocument.Parse("{\"status\":\"" + status + "\",\"message\":\"UNTRANSLATED_MESSAGE_MUST_NOT_APPEAR\"}");
            var text = UsageBalanceText(balance.RootElement);
            check(text.Length > 0 && !text.Contains("UNTRANSLATED_MESSAGE_MUST_NOT_APPEAR"),
                "Balance status is localized from protocol status without displaying upstream message: " + status);
        }
        using (var balance = JsonDocument.Parse("{\"status\":\"error\",\"error_code\":\"permission\"}"))
            check(UsageBalanceText(balance.RootElement) == L.T("当前 API Key 没有查询余额的权限；AI 调用仍可能正常。"),
                "Balance permission failures explain that inference may still work without recommending a management key");
        using (var balance = JsonDocument.Parse("{\"status\":\"error\",\"error_code\":\"permission\",\"diagnostic\":\"[stage=balance; HTTP=403]\"}"))
            check(UsageBalanceText(balance.RootElement).Contains("HTTP=403"), "Balance errors retain numeric HTTP diagnostics");
        using (var balance = JsonDocument.Parse("{\"status\":\"error\",\"error_code\":\"authentication\"}"))
            check(UsageBalanceText(balance.RootElement) == L.T("余额查询的 API Key 认证失败，请检查已保存的密钥。"),
                "Balance authentication failures have a precise localized explanation");
        var savedEnabled = notificationsEnabled; var savedQuiet = appliedQuietEnabled;
        var savedStart = appliedQuietStart; var savedEnd = appliedQuietEnd;
        try {
            notificationsEnabled = false; appliedQuietEnabled = false;
            check(!NativeNotificationsAllowed(), "Native presentation guard discards pending system notices while muted");
            notificationsEnabled = true; appliedQuietEnabled = false;
            check(NativeNotificationsAllowed(), "Notifications can resume independently of monitoring");
            appliedQuietEnabled = true; appliedQuietStart = appliedQuietEnd = "09:00";
            check(!NativeNotificationsAllowed(), "Equal quiet-hour endpoints silence native notifications all day");
        }
        finally { notificationsEnabled = savedEnabled; appliedQuietEnabled = savedQuiet; appliedQuietStart = savedStart; appliedQuietEnd = savedEnd; }
    }

    async Task ExportDiagnostics()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        var picked = await picker.PickSingleFolderAsync();
        if (picked == null || exitRequested) return;
        var result = await Assistant("diagnostics", new { directory = picked.Path });
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("诊断包已导出"),
            Content = Stack(Note(L.T("诊断包仅包含脱敏的运行信息，不包含密钥、邮件正文或附件。")),
                new TextBox { Text = JsonText(result, "path"), IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true }),
            PrimaryButtonText = L.T("打开文件夹"), CloseButtonText = L.T("关闭") };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) Open(picked.Path);
    }
    async Task BackfillHistory()
    {
        if (SettingsDirty("mail")) throw new InvalidOperationException(L.T("请先保存此页设置，再测试连接。"));
        var start = new CalendarDatePicker { Header = L.T("起始日期"), Date = DateTimeOffset.Now.AddDays(-7), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var end = new CalendarDatePicker { Header = L.T("结束日期"), Date = DateTimeOffset.Now, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        JsonElement snapshot = default;
        var senderSearch = new TextBox { PlaceholderText = L.T("搜索邮件标题或发件人"), Visibility = Visibility.Collapsed };
        var selectAllCandidates = HistorySelectionButton("全选");
        var selectNoCandidates = HistorySelectionButton("全不选");
        var selectCurrentSearchCandidates = HistorySelectionButton("全选当前搜索结果");
        var candidateActions = HistoryColumns(selectAllCandidates, selectNoCandidates, selectCurrentSearchCandidates);
        candidateActions.Visibility = Visibility.Collapsed;
        var applyMailPolicy = HistoryPolicyControl();
        var policyNote = new TextBlock {
            Text = L.T("规则包括发件人黑名单／白名单和“不总结垃圾邮件”；关闭后本次补总结包含所有未总结邮件。"),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .75
        };
        var candidatesPanel = new StackPanel { Spacing = 3 };
        var candidatesScroll = Scroll(candidatesPanel); candidatesScroll.Visibility = Visibility.Collapsed;
        var selectedUids = new System.Collections.Generic.HashSet<long>();
        var candidateRows = new System.Collections.Generic.List<(long Uid, string Sender, string Subject, CheckBox Check)>();
        var previewButton = new Button { Content = L.T("查看待处理数量") };
        var mailbox = new ComboBox { Header = L.T("邮箱"), HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
        foreach (var profile in mailboxProfiles) mailbox.Items.Add(new ComboBoxItem {
            Content = JsonText(profile, "account"), Tag = JsonText(profile, "id")
        });
        mailbox.SelectedIndex = mailboxProfiles.FindIndex(profile => JsonText(profile, "id") == SelectedMailboxDraftId);
        if (mailbox.SelectedIndex < 0 && mailbox.Items.Count > 0) mailbox.SelectedIndex = 0;
        previewButton.IsEnabled = mailbox.SelectedIndex >= 0;
        var previewGeneration = 0; var loading = false;
        string MailboxId() => (mailbox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("补总结历史邮件"),
            PrimaryButtonText = L.T("确认加入总结队列"), IsPrimaryButtonEnabled = false, CloseButtonText = L.T("取消") };
        void RefreshCandidateSelection()
        {
            var query = senderSearch.Text.Trim();
            foreach (var row in candidateRows)
                row.Check.Visibility = HistoryCandidateMatches(query, row.Sender, row.Subject)
                    ? Visibility.Visible : Visibility.Collapsed;
            var selectedCount = candidateRows.Count(row => selectedUids.Contains(row.Uid));
            var visibleRows = candidateRows.Where(row => row.Check.Visibility == Visibility.Visible).ToArray();
            selectAllCandidates.IsEnabled = candidateRows.Any(row => !selectedUids.Contains(row.Uid));
            selectNoCandidates.IsEnabled = selectedCount > 0;
            selectCurrentSearchCandidates.IsEnabled = visibleRows.Any(row => !selectedUids.Contains(row.Uid));
            message.Text = L.T("待总结：") + selectedCount + " / " + candidateRows.Count + "\n" +
                L.T("已总结：") + JsonText(snapshot, "already_summarized", "0") +
                ((applyMailPolicy.IsChecked ?? false)
                    ? "\n" + L.T("按邮件屏蔽规则跳过：") + JsonText(snapshot, "policy_skipped", "0")
                    : "") +
                "\n" + L.T("确认后会消耗所选 AI 的额度；暂停监听时只加入队列，开始监听后处理。");
            dialog.IsPrimaryButtonEnabled = selectedCount > 0;
        }
        void Invalidate()
        {
            ++previewGeneration;
            snapshot = default; selectedUids.Clear(); candidateRows.Clear(); candidatesPanel.Children.Clear();
            dialog.IsPrimaryButtonEnabled = false; message.Text = "";
            senderSearch.Text = "";
            senderSearch.Visibility = candidatesScroll.Visibility = Visibility.Collapsed;
            candidateActions.Visibility = Visibility.Collapsed;
        }
        mailbox.SelectionChanged += (_, _) => { Invalidate(); previewButton.IsEnabled = !loading && mailbox.SelectedIndex >= 0; };
        start.DateChanged += (_, _) => Invalidate(); end.DateChanged += (_, _) => Invalidate();
        applyMailPolicy.Checked += (_, _) => Invalidate();
        applyMailPolicy.Unchecked += (_, _) => Invalidate();
        senderSearch.TextChanged += (_, _) => { if (snapshot.ValueKind == JsonValueKind.Object) RefreshCandidateSelection(); };
        selectAllCandidates.Click += (_, _) => {
            SetHistoryCandidateSelection(candidateRows.Select(row => (row.Uid, row.Sender, row.Subject)),
                selectedUids, "", true);
            foreach (var row in candidateRows) row.Check.IsChecked = selectedUids.Contains(row.Uid);
            RefreshCandidateSelection();
        };
        selectNoCandidates.Click += (_, _) => {
            SetHistoryCandidateSelection(candidateRows.Select(row => (row.Uid, row.Sender, row.Subject)),
                selectedUids, "", false);
            foreach (var row in candidateRows) row.Check.IsChecked = selectedUids.Contains(row.Uid);
            RefreshCandidateSelection();
        };
        selectCurrentSearchCandidates.Click += (_, _) => {
            SetHistoryCandidateSelection(candidateRows.Select(row => (row.Uid, row.Sender, row.Subject)),
                selectedUids, senderSearch.Text, true);
            foreach (var row in candidateRows) row.Check.IsChecked = selectedUids.Contains(row.Uid);
            RefreshCandidateSelection();
        };
        previewButton.Click += async (_, _) => {
            dialog.IsPrimaryButtonEnabled = false; previewButton.IsEnabled = false; loading = true;
            var generation = ++previewGeneration;
            var requestedMailbox = MailboxId();
            snapshot = default; selectedUids.Clear(); candidateRows.Clear(); candidatesPanel.Children.Clear();
            senderSearch.Visibility = candidatesScroll.Visibility = candidateActions.Visibility = Visibility.Collapsed;
            try {
                if (!start.Date.HasValue || !end.Date.HasValue || start.Date.Value.Date > end.Date.Value.Date)
                    throw new InvalidOperationException(L.T("请选择有效的起始和结束日期。"));
                message.Text = L.T("正在读取邮件数量，不会调用 AI…");
                if (string.IsNullOrWhiteSpace(requestedMailbox)) throw new InvalidOperationException(L.T("请选择邮箱"));
                var result = await Assistant("history_preview", HistoryPreviewRequest(
                    start.Date.Value.ToString("yyyy-MM-dd"), end.Date.Value.ToString("yyyy-MM-dd"),
                    requestedMailbox, applyMailPolicy.IsChecked ?? false));
                if (generation != previewGeneration) return;
                snapshot = result;
                if ((snapshot.TryGetProperty("messages", out var items) || snapshot.TryGetProperty("candidates", out items)) &&
                    items.ValueKind == JsonValueKind.Array) {
                    foreach (var item in items.EnumerateArray()) {
                        if (!item.TryGetProperty("uid", out var uidValue) || !uidValue.TryGetInt64(out var uid)) continue;
                        var sender = JsonText(item, "sender", L.T("未知发件人"));
                        var subject = JsonText(item, "subject", L.T("无标题"));
                        var received = JsonText(item, "received_at", JsonText(item, "date", ""));
                        var check = new CheckBox { IsChecked = true, HorizontalAlignment = HorizontalAlignment.Stretch,
                            HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 0, Content = Stack(
                            new TextBlock { Text = subject, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
                            new TextBlock { Text = sender + (string.IsNullOrWhiteSpace(received) ? "" : " · " + received),
                                TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .75 }), Margin = new Thickness(0, 2, 0, 2) };
                        selectedUids.Add(uid);
                        candidateRows.Add((uid, sender, subject, check));
                        candidatesPanel.Children.Add(check);
                        check.Checked += (_, _) => { selectedUids.Add(uid); RefreshCandidateSelection(); };
                        check.Unchecked += (_, _) => { selectedUids.Remove(uid); RefreshCandidateSelection(); };
                    }
                }
                var hasCandidates = candidateRows.Count > 0;
                senderSearch.Visibility = candidatesScroll.Visibility = candidateActions.Visibility = hasCandidates ? Visibility.Visible : Visibility.Collapsed;
                if (hasCandidates) RefreshCandidateSelection();
                else {
                    message.Text = L.T("待处理邮件列表为空，请重新查询日期范围。") + "\n" +
                        L.T("已总结：") + JsonText(snapshot, "already_summarized", "0") +
                        ((applyMailPolicy.IsChecked ?? false)
                            ? "\n" + L.T("按邮件屏蔽规则跳过：") + JsonText(snapshot, "policy_skipped", "0")
                            : "");
                    dialog.IsPrimaryButtonEnabled = false;
                }
            } catch (Exception error) {
                if (generation == previewGeneration) message.Text = L.T(error.Message);
                PresentError(error.Message);
            }
            finally { loading = false; previewButton.IsEnabled = mailbox.SelectedIndex >= 0; }
        };
        var options = Stack(Note(L.T("日期按邮箱服务器的收件日期筛选。")), mailbox,
            HistoryColumns(start, end), applyMailPolicy, policyNote, previewButton);
        var size = layout.XamlRoot.Size;
        var content = HistoryDialogLayout(options, Stack(senderSearch, candidateActions), candidatesScroll, message,
            Math.Max(220, Math.Min(720, size.Width - 112)), Math.Max(180, Math.Min(680, size.Height - 220)));
        dialog.Resources["ContentDialogMaxWidth"] = 820d;
        dialog.Content = content;
        void ResizeHistoryDialog()
        {
            var available = layout.XamlRoot.Size;
            content.Width = Math.Max(220, Math.Min(720, available.Width - 112));
            content.Height = Math.Max(180, Math.Min(680, available.Height - 220));
            if (content.Children[0] is ScrollViewer optionScroll) optionScroll.MaxHeight = Math.Max(90, content.Height * .45);
            if (content.Children[3] is ScrollViewer statusScroll) statusScroll.MaxHeight = Math.Max(60, content.Height * .25);
        }
        void RootSizeChanged(XamlRoot _, XamlRootChangedEventArgs __) => ResizeHistoryDialog();
        layout.XamlRoot.Changed += RootSizeChanged;
        ContentDialogResult confirmation;
        try { confirmation = await dialog.ShowAsync(); }
        finally { layout.XamlRoot.Changed -= RootSizeChanged; ++previewGeneration; }
        if (confirmation == ContentDialogResult.Primary && snapshot.ValueKind == JsonValueKind.Object) {
            var chosen = candidateRows.Where(row => selectedUids.Contains(row.Uid)).Select(row => row.Uid).ToArray();
            if (chosen.Length == 0) return;
            var result = await Assistant("history_queue", new { preview_id = JsonText(snapshot, "preview_id"), selected_uids = chosen });
            detail.Text = L.T("已加入总结队列：") + JsonText(result, "count", "0");
        }
    }
    static string UsageNumber(JsonElement data, string key)
    {
        if (!data.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null ||
            !decimal.TryParse(value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return L.T("未知");
        if ((key == "input_tokens" || key == "output_tokens") && data.TryGetProperty("groups", out var groups) &&
            data.TryGetProperty("calls", out var calls) && calls.GetInt32() > 0) {
            var anyKnown = false;
            foreach (var group in groups.EnumerateArray())
                if (group.TryGetProperty(key, out var groupValue) && groupValue.ValueKind == JsonValueKind.Number) anyKnown = true;
            if (!anyKnown) return L.T("未知");
        }
        return number.ToString("#,0.########", CultureInfo.InvariantCulture);
    }
    static string UsageCost(JsonElement data, string amountKey = "estimated_cost", string currencyKey = "currency")
    {
        var amount = UsageNumber(data, amountKey);
        return amount == L.T("未知") ? amount : amount + " " + JsonText(data, currencyKey);
    }
    static string UsageGroupText(JsonElement group) =>
        JsonText(group, "provider") + " · " + JsonText(group, "model") + "\n" +
        L.T("调用次数：") + UsageNumber(group, "calls") + "\n" + L.T("输入 Token：") + UsageNumber(group, "input_tokens") +
        "\n" + L.T("输出 Token：") + UsageNumber(group, "output_tokens") + "\n" +
        L.T("上游返回费用：") + UsageCost(group, "actual_cost", "actual_currency") + "\n" +
        L.T("上游费用覆盖调用数：") + UsageNumber(group, "actual_cost_calls") + "\n" +
        L.T("本地估算费用：") + UsageCost(group) + "\n" +
        L.T("本地估算覆盖调用数：") + UsageNumber(group, "estimated_cost_calls") + "\n" +
        L.T("费用未知的调用：") + UsageNumber(group, "unknown_cost_calls") + "\n\n";
    static string UsageBalanceText(JsonElement data)
    {
        switch (JsonText(data, "status")) {
            case "unsupported": return L.T("当前服务商或基础地址不支持查询账户余额。仅支持官方 DeepSeek 和 OpenRouter。");
            case "not_api": return L.T("当前使用 Codex 或 Harness，无法查询 API 账户余额。");
            case "ok": break;
            default:
                var friendly = JsonText(data, "error_code") switch {
                    "permission" => L.T("当前 API Key 没有查询余额的权限；AI 调用仍可能正常。"),
                    "authentication" or "invalid_key" => L.T("余额查询的 API Key 认证失败，请检查已保存的密钥。"),
                    "missing_key" => L.T("尚未保存 API Key，请先在 AI 服务页保存密钥。"),
                    "credentials" => L.T("无法读取已保存的 API Key，请检查系统凭据存储并重新保存密钥。"),
                    "timeout" => L.T("账户余额查询超时，请稍后重试并检查网络。"),
                    "rate_limit" => L.T("账户余额查询过于频繁，请稍后重试。"),
                    "tls" => L.T("账户余额查询的安全连接失败，请检查网络代理与系统证书。"),
                    "dns" => L.T("无法解析余额查询服务器地址，请检查网络与 DNS。"),
                    "invalid_response" or "response_too_large" => L.T("服务商返回了无法识别的余额响应。"),
                    _ => L.T("账户余额查询失败，请检查已保存的 AI 设置、网络或服务商状态。")
                };
                var diagnostic = JsonText(data, "diagnostic");
                return friendly + (diagnostic.Length == 0 ? "" : "\n" + diagnostic);
        }
        var text = JsonText(data, "provider");
        if (data.TryGetProperty("balances", out var balances)) foreach (var balance in balances.EnumerateArray()) {
            var currency = JsonText(balance, "currency");
            text += "\n" + L.T("账户余额：") + UsageNumber(balance, "total_balance") + " " + currency;
            if (balance.TryGetProperty("granted_balance", out var granted) && granted.ValueKind != JsonValueKind.Null)
                text += "\n" + L.T("赠送余额：") + UsageNumber(balance, "granted_balance") + " " + currency;
            if (balance.TryGetProperty("topped_up_balance", out var topped) && topped.ValueKind != JsonValueKind.Null)
                text += "\n" + L.T("充值余额：") + UsageNumber(balance, "topped_up_balance") + " " + currency;
        }
        return text + "\n" + L.T("查询时间：") + JsonText(data, "checked_at");
    }
    async Task ShowUsage()
    {
        var snapshot = await Assistant("usage");
        var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        void Render(JsonElement data) => summary.Text = L.T("调用次数：") + UsageNumber(data, "calls") + "\n" +
            L.T("输入 Token：") + UsageNumber(data, "input_tokens") + "\n" + L.T("输出 Token：") + UsageNumber(data, "output_tokens") + "\n" +
            L.T("用量未知的调用：") + UsageNumber(data, "unknown_usage_calls") + "\n" +
            L.T("费用未知的调用：") + UsageNumber(data, "unknown_cost_calls");
        Render(snapshot);
        var breakdown = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        if (snapshot.TryGetProperty("groups", out var groups)) foreach (var group in groups.EnumerateArray())
            breakdown.Text += UsageGroupText(group);
        var balanceResult = new TextBlock { Text = L.T("尚未查询账户余额。"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var balanceButton = new Button { Content = L.T("查询账户余额") };
        balanceButton.Click += async (_, _) => {
            balanceButton.IsEnabled = false; balanceResult.Text = L.T("正在查询账户余额…");
            try { balanceResult.Text = UsageBalanceText(await Assistant("usage_balance")); }
            catch (Exception error) { balanceResult.Text = L.T(error.Message); PresentError(error.Message); }
            finally { balanceButton.IsEnabled = true; }
        };

        await new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("费用与用量"), CloseButtonText = L.T("关闭"),
            Content = Scroll(Stack(summary, breakdown,
                Note(L.T("输入 Token 是发给 AI 的内容，包括原邮件、附件和对话；输出 Token 是 AI 返回的内容。")),
                Note(L.T("上游返回费用与本地估算费用分别显示，不相加。只有缺少上游费用的调用才使用本地估算。未知不代表免费；覆盖调用数表明已知费用涉及多少次本软件调用，不能推断完整账单。")),
                Note(L.T("Codex 与 Harness 的订阅费用无法由本工具推算。")),
                Heading(L.T("账户余额")), balanceButton, balanceResult,
                Note(L.T("仅手动查询，不生成 AI 内容。账户余额可能包含其他应用的消费，不能用于归属本软件费用。查询使用已保存的 AI 设置。")),
                Note(L.T("OpenRouter 余额接口可能要求管理权限，普通推理 Key 可能返回 403。无需为了查询余额将推理 Key 换成管理 Key。")))) }.ShowAsync();
    }
}
