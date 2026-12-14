using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace BensonMail;

sealed partial class MainWindow
{
    DateTime? lastCheckAt;
    void ConfigureTrayCommands()
    {
        var state = new NativeTray.Command("", () => { }) { Enabled = false };
        var last = new NativeTray.Command("", () => { }) { Enabled = false };
        var frequency = new NativeTray.Command("", () => { }) { Enabled = false };
        var notifications = new NativeTray.Command("", () => DispatcherQueue.TryEnqueue(async () =>
            await Guard(() => SaveNotificationPreferences(!notificationsEnabled))));
        var help = new NativeTray.Command("", () => DispatcherQueue.TryEnqueue(async () => await Guard(OpenQuickStartGuide)));
        tray.Commands.AddRange(new[] { state, last, frequency,
            new NativeTray.Command(L.T("打开窗口"), () => DispatcherQueue.TryEnqueue(Restore)),
            new NativeTray.Command(L.T("开始／暂停监听"), () => DispatcherQueue.TryEnqueue(async () => await Guard(ToggleService))),
            notifications,
            new NativeTray.Command(L.T("立即检查"), () => DispatcherQueue.TryEnqueue(async () => { if (!check.IsEnabled) return; check.IsEnabled = false; await Guard(async () => { try { await Call("check"); } catch { check.IsEnabled = true; throw; } }); })),
            new NativeTray.Command(L.T("打开报告文件夹"), () => DispatcherQueue.TryEnqueue(async () => await Guard(OpenReportFolder))),
            new NativeTray.Command(L.T("打开最新报告"), () => DispatcherQueue.TryEnqueue(async () => await Guard(OpenLatestReport))),
            new NativeTray.Command(L.T("通用设置"), () => DispatcherQueue.TryEnqueue(async () => { Restore(); await Guard(() => NavigateSettings(3)); })),
            help,
            new NativeTray.Command(L.T("退出邮件小秘书"), () => DispatcherQueue.TryEnqueue(async () => await Exit())) });
        tray.MenuOpening += () => {
            state.Text = status.Text;
            last.Text = L.T("最近检查：") + (lastCheckAt?.ToString("HH:mm:ss") ?? L.T("尚未检查"));
            frequency.Text = L.T("自定义间隔（秒）") + ": " + interval.Text;
            notifications.Text = L.T(notificationsEnabled ? "暂停系统通知" : "恢复系统通知");
            help.Text = L.T("使用指南");
            tray.Commands[6].Enabled = check.IsEnabled;
        };
    }
    async Task OpenReportFolder()
    {
        var config = await bridge.Call("config");
        var path = JsonText(config, "output_dir"); System.IO.Directory.CreateDirectory(path); Open(path);
    }
    async Task OpenLatestReport()
    {
        var rows = await bridge.Call("reports", new { });
        var latest = rows.EnumerateArray().FirstOrDefault();
        if (latest.ValueKind == JsonValueKind.Object) Open(JsonText(latest, "path"));
        else detail.Text = L.Bootstrap("尚无报告。", "No reports yet.", "Todavía no hay informes.");
    }
    Button KnownSenderButton()
    {
        var menu = new MenuFlyout();
        var button = new Button { Content = L.Bootstrap("选择已有发件人", "Choose a known sender", "Elegir remitente conocido"), Flyout = menu };
        menu.Opening += async (_, _) => {
            try {
                var rows = await bridge.Call("reports", new { });
                menu.Items.Clear();
                var all = new MenuFlyoutItem { Text = L.T("全部") }; all.Click += (_, _) => sender.Text = ""; menu.Items.Add(all);
                foreach (var name in rows.EnumerateArray().Select(row => JsonText(row, "sender"))
                    .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value)) {
                    var item = new MenuFlyoutItem { Text = name }; item.Click += (_, _) => sender.Text = name; menu.Items.Add(item);
                }
            } catch (Exception error) { PresentError(error.Message); }
        };
        return button;
    }
    async Task ShowRuntimeLog()
    {
        var log = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 13,
            IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, Padding = new Thickness(0, 0, 8, 0) };
        var entries = Scroll(log);
        var refresh = new Button { Content = L.Bootstrap("刷新", "Refresh", "Actualizar") };
        var close = new Button { Content = L.T("关闭"), HorizontalAlignment = HorizontalAlignment.Right };
        var footer = new Grid { ColumnSpacing = 12 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(refresh);
        Grid.SetColumn(close, 1); footer.Children.Add(close);
        var dialogBody = new Grid { Width = Math.Min(700, Math.Max(420, layout.ActualWidth - 70)),
            Height = Math.Min(460, Math.Max(300, layout.ActualHeight - 90)), RowSpacing = 12 };
        dialogBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        dialogBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        dialogBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        dialogBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        dialogBody.Children.Add(Heading(L.T("运行记录")));
        Grid.SetRow(entries, 1); dialogBody.Children.Add(entries);
        var status = Note("");
        status.IsTextSelectionEnabled = true;
        status.Visibility = Visibility.Collapsed;
        Grid.SetRow(status, 2); dialogBody.Children.Add(status);
        Grid.SetRow(footer, 3); dialogBody.Children.Add(footer);
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Content = dialogBody, FontFamily = MailTypography.Font };
        dialog.Resources["ContentDialogMaxWidth"] = dialogBody.Width + 64;
        dialog.Resources["ContentDialogMinWidth"] = dialogBody.Width + 48;

        async Task Refresh()
        {
            refresh.IsEnabled = false;
            status.Visibility = Visibility.Collapsed;
            try {
                var result = await bridge.Call("runtime_log");
                var text = LocalizedRuntimeLog(JsonText(result, "text"));
                log.Text = string.IsNullOrWhiteSpace(text)
                    ? L.Bootstrap("暂无运行记录。", "No runtime records yet.", "Todavía no hay registros.") : text;
                entries.ChangeView(null, 0, null, true);
            } catch (Exception error) {
                status.Text = L.T(error.Message);
                status.Visibility = Visibility.Visible;
                PresentError(error.Message);
            } finally { refresh.IsEnabled = true; }
        }
        refresh.Click += async (_, _) => await Refresh();
        close.Click += (_, _) => dialog.Hide();
        await Refresh();
        await dialog.ShowAsync();
    }
    static string LocalizedRuntimeLog(string text)
    {
        // Only the app's finite state labels are translated. Timestamps and
        // diagnostic JSON remain byte-for-byte readable for troubleshooting.
        return string.Join("\n", text.Split('\n').Select(line => {
            var separator = line.IndexOf("  ", StringComparison.Ordinal);
            if (separator <= 0 || !DateTimeOffset.TryParse(line[..separator], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _)) return line;
            var suffix = line[(separator + 2)..];
            var state = suffix.TrimEnd('\r');
            if (state is not ("已暂停" or "运行中" or "正在检查" or "正在分析" or "需要检查")) return line;
            return line[..(separator + 2)] + L.T(state) + (suffix.EndsWith('\r') ? "\r" : "");
        }));
    }
    static void RuntimeLogLanguageSelfTest(Action<bool, string> check)
    {
        const string timestamp = "2026-11-17T10:20:30+08:00";
        const string diagnostic = "{\r\n  \"error_code\": \"SMTP_AUTH\",\r\n  \"detail\": \"正在分析\"\r\n}";
        var source = string.Join("\r\n", new[] { "已暂停", "运行中", "正在检查", "正在分析", "需要检查" }
            .Select(state => timestamp + "  " + state)) + "\r\n" + diagnostic;
        var expected = string.Join("\r\n", new[] { "已暂停", "运行中", "正在检查", "正在分析", "需要检查" }
            .Select(state => timestamp + "  " + L.T(state))) + "\r\n" + diagnostic;
        check(LocalizedRuntimeLog(source) == expected &&
            LocalizedRuntimeLog("mail@example.invalid  正在分析") == "mail@example.invalid  正在分析",
            "Runtime log localizes finite status labels in " + L.Code + " while preserving timestamps, line endings and diagnostics");
    }
}
