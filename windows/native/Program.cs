using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace BensonMail;

internal static class OAuthApplicationCredentials
{
    // Provider client IDs are public app configuration, but are owned by Email
    // Assistant. They are intentionally supplied by the application build,
    // never requested from mailbox users.
    internal static string ClientId(string provider) =>
        provider switch
        {
            "gmail" => "640358589822-03flkackm9gfur52kqvqoh9s70rudon1.apps.googleusercontent.com",
            "outlook" => "1e9563b1-fc17-450d-8221-12eed69e1980",
            _ => "",
        };
    internal static string ClientSecret(string provider)
    {
        if (provider != "gmail") return "";
        using var stream = typeof(OAuthApplicationCredentials).Assembly.GetManifestResourceStream("BensonMail.oauth-build.json");
        if (stream is null) return "";
        using var configuration = JsonDocument.Parse(stream);
        return configuration.RootElement.GetProperty("google_client_secret").GetString() ?? "";
    }
}

internal static class Program
{
    internal static string[] Args = Array.Empty<string>();
    internal static bool Uninstall => Path.GetFileName(Environment.ProcessPath ?? "").StartsWith("Uninstall-BensonMail-", StringComparison.OrdinalIgnoreCase);
    internal static void Trace(string stage)
    {
        // Record ordinary launches as well: field failures cannot rely on CI flags.
        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "BensonMail-startup-trace.txt"),
            DateTimeOffset.Now.ToString("O") + " " + stage + Environment.NewLine); } catch { }
        var index = Array.IndexOf(Args, "--self-test");
        if (index < 0) index = Array.IndexOf(Args, "--uninstall-ui-test");
        if (index >= 0 && index + 1 < Args.Length)
            File.AppendAllText(Args[index + 1] + ".startup.txt", stage + Environment.NewLine);
    }
    [STAThread]
    static void Main(string[] args)
    {
        Args = args;
        try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "BensonMail-startup-trace.txt"), ""); } catch { }
        AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
            StartupFailure(eventArgs.ExceptionObject as Exception ?? new Exception("Unhandled process failure"));
        try { Run(args); }
        catch (Exception error) { StartupFailure(error); Environment.ExitCode = 1; }
    }
    internal static void StartupFailure(Exception error)
    {
        var path = Path.Combine(Path.GetTempPath(), "BensonMail-startup-error.txt");
        try { File.WriteAllText(path, DateTimeOffset.Now.ToString("O") + Environment.NewLine + error); } catch { }
        Trace("Startup failure: " + error.GetType().Name + " HRESULT=0x" + error.HResult.ToString("X8"));
        // Avoid localization here: its own initialization may be the failure.
        try { Desktop.StartupMessage("Mail Assistant startup failed.\n" + path + "\n" + error.GetType().Name + " (0x" + error.HResult.ToString("X8") + ")"); } catch { }
    }
    static void Run(string[] args)
    {
        // The official Windows App SDK module initializer establishes the shared
        // runtime dependency before Main, including with DISABLE_XAML_GENERATED_MAIN.
        // Do not call Bootstrap.Initialize again or shut it down before Application exits.
        Args = args;
        var networkProbe = Array.IndexOf(args, "--update-network-test");
        if (networkProbe >= 0 && networkProbe + 1 < args.Length) {
            Environment.ExitCode = UpdateTransport.NetworkProbe(args[networkProbe + 1]).GetAwaiter().GetResult();
            return;
        }
        var handoffTest = Array.IndexOf(args, "--update-handoff-test");
        if (handoffTest >= 0 && handoffTest + 1 < args.Length) {
            var fixtureRoot = Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))?.FullName;
            if (fixtureRoot == null || !File.Exists(Path.Combine(fixtureRoot, ".benson-uninstall-fixture"))) { Environment.ExitCode = 2; return; }
            using var heldMutex = new Mutex(false, @"Local\BensonMail-" + Environment.UserName);
            File.WriteAllText(args[handoffTest + 1], "ready");
            Thread.Sleep(8000); // Synthetic installer wait test only: no email, configuration, or AI access.
            return;
        }
        if (AppLifetime.TestProcess(args)) return;
        if (UpdateInstall.Fixture(args)) return;
        L.Initialize();
        Trace("Main");
        if (Uninstall) {
            try { if (UninstallWindow.StageBeforeWindow()) return; }
            catch (Exception error) {
                Desktop.Message(L.T("卸载未完成：") + L.T(error.Message));
                Environment.ExitCode = 1; return;
            }
        }
        WinRT.ComWrappersSupport.InitializeComWrappers();
        using var mutex = new Mutex(false, Uninstall ? null : @"Local\BensonMail-" + Environment.UserName, out var created);
        if (!created) { Desktop.Message(L.T("邮件小秘书已经运行，请点击任务栏右下角的信封。")); return; }
        try
        {
            Application.Start(initialization =>
            {
                Trace("Application.Start");
                SynchronizationContext.SetSynchronizationContext(
                    new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(
                        Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()));
                _ = new MailApp();
            });
        }
        catch (Exception e)
        {
            StartupFailure(e);
            Environment.ExitCode = 1;
        }
    }
}

public sealed partial class MailApp : Application
{
    Window? window;
    public MailApp()
    {
        Program.Trace("App constructor");
        UnhandledException += (_, e) =>
        {
            Program.Trace("Unhandled: " + e.Exception.GetType().Name);
            var index = Array.IndexOf(Program.Args, "--self-test");
            if (index < 0) index = Array.IndexOf(Program.Args, "--uninstall-ui-test");
            if (index >= 0)
            {
                File.WriteAllText(Program.Args[index + 1], JsonSerializer.Serialize(new { ok = false, error = e.Exception.ToString() }));
                e.Handled = true;
                Environment.Exit(1);
            }
            else Program.StartupFailure(e.Exception);
        };
        InitializeComponent();
        Program.Trace("Control resources");
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Program.Trace("OnLaunched");
        window = Program.Uninstall ? new UninstallWindow() : new MainWindow();
        if (window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
        window.Activate();
        Program.Trace("Activated");
    }
}

sealed class Bridge : IDisposable
{
    readonly Process process;
    readonly Task<string> stderrFacts;
    readonly Dictionary<long, TaskCompletionSource<JsonElement>> pending = new();
    readonly object gate = new();
    readonly SemaphoreSlim writes = new(1);
    long sequence;
    volatile bool shuttingDown;
    Exception? terminalFailure;
    public event Action<JsonElement>? Event;
    public Bridge(string? fixture)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "MailWorker.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.ArgumentList.Add("--bridge");
        start.ArgumentList.Add("--launcher");
        start.ArgumentList.Add(Environment.ProcessPath!);
        if (fixture != null) { start.ArgumentList.Add("--fixture"); start.ArgumentList.Add(fixture); }
        process = Process.Start(start) ?? throw new InvalidOperationException(L.T("后台启动失败。"));
        stderrFacts = WorkerDiagnostics.CaptureStderr(process.StandardError);
        _ = Task.Run(Read);
    }
    async Task Read()
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is string line)
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.TryGetProperty("event", out var ev)) { Event?.Invoke(ev.Clone()); continue; }
                if (!root.TryGetProperty("id", out var id) || !id.TryGetInt64(out var key)) {
                    if (root.TryGetProperty("ok", out var fatal) && fatal.ValueKind == JsonValueKind.False)
                        throw new InvalidOperationException(WorkerDiagnostics.Message(root, L.T("操作失败，请重试。")));
                    continue;
                }
                TaskCompletionSource<JsonElement>? source;
                lock (gate) { pending.Remove(key, out source); }
                if (root.GetProperty("ok").GetBoolean())
                    source?.TrySetResult(root.GetProperty("result").Clone());
                else source?.TrySetException(new InvalidOperationException(WorkerDiagnostics.Message(root, L.T("操作失败，请重试。"))));
            }
            throw new IOException(L.T("邮件后台已退出，请重新打开程序。") + " " + WorkerDiagnostics.Exit(process));
        }
        catch (Exception error)
        {
            string stderr = "";
            try { stderr = await stderrFacts.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            var e = new IOException(error.Message + " [stage=worker_protocol] " + WorkerDiagnostics.NativeCode(error) + stderr, error);
            lock (gate)
            {
                terminalFailure = e;
                foreach (var source in pending.Values) source.TrySetException(e);
                pending.Clear();
            }
            if (shuttingDown) return;
            using var failureEvent = JsonDocument.Parse(JsonSerializer.Serialize(new { status = L.T("后台已停止"), detail = e.Message }));
            Event?.Invoke(failureEvent.RootElement.Clone());
        }
    }
    public async Task<JsonElement> Call(string command, object? data = null)
    {
        if (command == "shutdown") shuttingDown = true;
        var id = Interlocked.Increment(ref sequence);
        var source = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate) {
            if (terminalFailure != null) throw new IOException(L.T("邮件后台不可用。") + " " + terminalFailure.Message, terminalFailure);
            pending.Add(id, source);
        }
        await writes.WaitAsync();
        try
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { id, command, data = data ?? new { } }));
            await process.StandardInput.FlushAsync();
        }
        catch { lock (gate) pending.Remove(id); throw; }
        finally { writes.Release(); }
        try {
            // A dead worker before its first request must not leave startup waiting forever.
            return command == "config" ? await source.Task.WaitAsync(TimeSpan.FromSeconds(60)) : await source.Task;
        } finally { lock (gate) pending.Remove(id); }
    }
    internal Task WaitForExit() => process.WaitForExitAsync();
    public void Dispose()
    {
        process.StandardInput.Close();
        process.Dispose();
    }
}

public sealed class Report
{
    public string path { get; set; }
    public string title { get; set; }
    public string sender { get; set; }
    public string time { get; set; }
    public string account { get; set; } = "";
    public string day { get; set; } = "";
    public string sender_email { get; set; } = "";
    public bool? attachments { get; set; }
    public bool original_available { get; set; }
    public bool is_multi_summary { get; set; }
    public Report(string path, string title, string sender, string time, bool? attachments)
    {
        this.path = path; this.title = title; this.sender = sender;
        this.time = time; this.attachments = attachments;
    }
    public override string ToString() => title + "\n" + sender + "  ·  " + time + (attachments == true ? L.T("  ·  有附件") : "");
}

sealed partial class MainWindow : Window
{
    readonly ComboBox languageChoice = new() { Header = L.T("界面语言"), HorizontalAlignment = HorizontalAlignment.Stretch };
    bool changingLanguage;
    Func<ContentDialog, Task<ContentDialogResult>>? languagePromptFixture;
    readonly Grid layout = new() { UseLayoutRounding = true, Language = L.Locale };
    readonly ListView navigation = new() { SelectionMode = ListViewSelectionMode.Single,
        BorderThickness = new Thickness(0), Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    readonly List<(string source, TextBlock label)> navigationLabels = new();
    readonly Grid pages = new() { Padding = new Thickness(24, 12, 24, 20) };
    readonly Grid reportPage = new() { RowSpacing = 12 };
    readonly Grid mailPage = new();
    readonly Grid aiPage = new();
    readonly TextBlock pageTitle = new() { Text = L.T("邮件报告"), FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    readonly TextBlock reportCount = new() { Opacity = .65, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock status = new() { Text = L.T("已暂停"), FontSize = 23, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    readonly TextBlock detail = new() { Text = L.T("正在加载设置…"), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    readonly TextBlock migrationWarning = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        FontSize = 12, Visibility = Visibility.Collapsed };
    readonly List<(string source, string error)> migrationProblems = new();
    readonly TextBox account = new() { Header = L.T("邮箱地址"), PlaceholderText = "name@example.com" };
    readonly PasswordBox mailSecret = new() { Header = L.T("应用专用密码/授权码（不是登录密码）"), PlaceholderText = L.T("连接信息未变时可留空保留") };
    readonly ComboBox mailProvider = new() { Header = L.T("邮箱服务商"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox mailHost = new() { Header = L.T("IMAP 收件服务器"), Text = "imap.163.com" };
    readonly TextBox mailPort = new() { Header = L.T("端口"), Text = "993" };
    readonly ComboBox mailSecurity = new() { Header = L.T("连接加密"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox mailAuth = new() { Visibility = Visibility.Collapsed };
    readonly TextBox oauthClientId = new() { Visibility = Visibility.Collapsed };
    readonly TextBox oauthTenant = new() { Visibility = Visibility.Collapsed };
    readonly ComboBox oauthModeChoice = new() { Header = L.T("登录方式"), HorizontalAlignment = HorizontalAlignment.Stretch };
    Button oauthLoginButton = null!;
    readonly TextBlock oauthPermissionNote = new() { Text = L.T("Gmail 浏览器登录使用 Gmail API 只读读取邮件，并在你确认后通过 Gmail API 发信；Outlook 浏览器登录使用 IMAP 收信和 SMTP 发信。"), TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = .75 };
    readonly TextBlock oauthConfigurationNotice = Note(L.T("浏览器登录功能暂未配置，请稍后再试。"));
    readonly ToggleSwitch gmailAiConsent = new() { Header = L.T("允许将 Gmail 邮件内容发送给已配置的 AI"), OnContent = L.T("允许"), OffContent = L.T("不允许") };
    readonly TextBlock gmailAiConsentNote = Note(L.T("开启后，自动总结和你主动使用的邮件问答、回复草稿会把正文及可读取的附件文字发送给你配置的 AI；可随时关闭，关闭后停止后续发送。"));
    readonly TextBox mailUsername = new() { Header = L.T("登录用户名（可选）"), PlaceholderText = L.T("留空使用邮箱地址") };
    readonly TextBlock mailLoginSummary = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Visibility = Visibility.Collapsed };
    readonly MailProxyControls mailProxy = new();
    readonly TextBox mailFolder = new() { Header = L.T("邮件文件夹"), Text = "INBOX" };
    readonly ToggleSwitch readAllMail = new() { Header = L.T("读取所有邮件文件夹"), OnContent = L.T("开启"), OffContent = L.T("关闭") };
    readonly List<JsonElement> mailPresets = new();
    readonly ComboBox savedMailboxes = new() { Header = L.T("已添加的邮箱"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly List<JsonElement> mailboxProfiles = new();
    bool loadingMailboxes;
    bool providerExplicitlySelected;
    bool settingProviderProgrammatically;
    string managedMailCredential = "";
    bool mainOAuthSigningIn;
    CancellationTokenSource? mainOAuthCancellation;
    readonly TextBox folder = new() { Header = L.T("报告保存文件夹") };
    readonly ToggleSwitch startup = new() { Header = L.T("登录 Windows 后自动启动"), OnContent = L.T("开启"), OffContent = L.T("关闭") };
    readonly ComboBox provider = new() { Header = L.T("分析方式"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox harnessPath = new() { Header = L.T("DeepSeek Harness 启动器"), PlaceholderText = L.T("dsh.cmd / dsh.exe 路径；留空自动查找") };
    readonly TextBox apiBase = new() { Header = L.T("基础地址"), PlaceholderText = L.T("https://服务商地址/v1") };
    readonly TextBox model = new() { Header = L.T("模型名"), PlaceholderText = L.T("填写服务商提供的模型名") };
    readonly PasswordBox apiKey = new() { Header = "API Key", PlaceholderText = L.T("留空保留此地址已保存的 Key") };
    readonly TextBox interval = new() { Text = "60", Width = 130, Header = L.T("自定义间隔（秒）") };
    string appliedReportQuery = "";
    Button reportSearchButton = null!;
    readonly TextBox search = new() { PlaceholderText = L.T("搜索正文、发件人、附件名"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox sender = new() { Header = L.T("发件人"), PlaceholderText = L.T("姓名或邮箱") };
    readonly CalendarDatePicker from = new() { Header = L.T("起始日期"), PlaceholderText = L.T("不限"), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly CalendarDatePicker to = new() { Header = L.T("结束日期"), PlaceholderText = L.T("不限"), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ComboBox attachment = new() { Header = L.T("附件"), HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ListView reports = new() { SelectionMode = ListViewSelectionMode.Single };
    readonly StackPanel reportFolderRows = new() { Spacing = 4 };
    readonly ScrollViewer reportFolderScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly CheckBox reportTree = new() { Content = L.T("报告树"), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock reportBreadcrumb = new() { TextWrapping = TextWrapping.NoWrap, FontSize = 12, Opacity = .7 };
    readonly TextBlock reportCurrentFolder = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    ScrollViewer reportPathScroll = null!;
    Grid reportFolderHeader = null!;
    Button reportTreeUp = null!;
    readonly List<Report> reportRows = new();
    readonly List<string> reportTreePath = new();
    sealed record ReportFolder(string Name);
    const string MultiSummaryTreeKey = "\u001fmulti-summary";
    const int MinimumMultiSummarySelection = 2;
    const int MaximumMultiSummarySelection = 100;
    Button multiSummaryButton = null!;
    Button reportBatchButton = null!;
    Button finishReportBatch = null!, selectAllReports = null!;
    readonly Dictionary<string, CheckBox> batchReportChecks = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> untrashableBatchPaths = new(StringComparer.OrdinalIgnoreCase);
    int untrashableSelectedCount;
    bool changingBatchChecks;
    MenuFlyoutItem batchDeleteReport = null!, batchTrashOriginal = null!, batchExportMail = null!;
    readonly HashSet<string> batchReportPaths = new(StringComparer.OrdinalIgnoreCase);
    bool reportBatchMode, reportBatchBusy;
    readonly MarkdownReportView preview = new() { VerticalAlignment = VerticalAlignment.Stretch };
    readonly Button toggle = new() { Content = L.T("开始监听"), CornerRadius = new CornerRadius(4) };
    readonly Button check = new() { Content = L.T("立即检查"), CornerRadius = new CornerRadius(4) };
    readonly NativeTray tray;
    readonly Bridge bridge;
    readonly AppLifetime lifetime;
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer searchTimer;
    readonly string? testResult;
    readonly string? fixture;
    readonly HashSet<string> notified = new();
    Button mailSaveButton = null!, aiSaveButton = null!;
    TextBlock summaryPromptDescription = null!;
    Button filterButton = null!;
    Button updateButton = null!;
    Button updateFallbackButton = null!;
    UpdateRelease? pendingUpdate;
    bool updateBusy;
    UpdateDownloadView? activeDownload;
    readonly TextBlock updateStatus = new() { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
    readonly UpdateClient updates = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BensonMail", "update-state.json"), UpdateClient.InstalledVersion);
    static string UserDataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BensonMail");
    static string LegalConsentPath => Path.Combine(UserDataDirectory, "legal-consent.json");
    static bool HasAcceptedLegalDocuments()
    {
        try {
            using var document = JsonDocument.Parse(File.ReadAllText(LegalConsentPath));
            return document.RootElement.TryGetProperty("accepted", out var accepted) && accepted.ValueKind == JsonValueKind.True &&
                document.RootElement.TryGetProperty("version", out var version) && version.GetString() == "2026-11-28";
        } catch { return false; }
    }
    static void SaveLegalDocumentAcceptance()
    {
        Directory.CreateDirectory(UserDataDirectory);
        File.WriteAllText(LegalConsentPath, JsonSerializer.Serialize(new { accepted = true, version = "2026-11-28", accepted_utc = DateTimeOffset.UtcNow }));
    }
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer updateTimer;
    FrameworkElement reportFilters = null!;
    bool initialized, running, exiting, exitRequested, detailIsUserSubject;
    long reportGeneration, previewGeneration;
    Report? SelectedReport => (reports.SelectedItem as ListViewItem)?.Tag as Report;

    public MainWindow()
    {
        Program.Trace("Window constructor");
        Title = L.T("邮件小秘书");
        var args = Program.Args;
        var testIndex = Array.IndexOf(args, "--self-test");
        testResult = testIndex >= 0 && testIndex + 1 < args.Length ? args[testIndex + 1] : null;
        fixture = testResult == null ? null : Path.Combine(Path.GetTempPath(), "BensonMail-native-test-" + Guid.NewGuid());
        AppWindow.Resize(new SizeInt32(1180, 850));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new SizeInt32(Math.Min(1180, area.Width - 40), Math.Min(850, area.Height - 40)));
        AppWindow.Move(new PointInt32(area.X + 20, area.Y + 20));
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "assets", "mail.ico"));
        SystemBackdrop = new MicaBackdrop();
        var frame = new Grid();
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            ExtendsContentIntoTitleBar = true;
            var caption = new Grid { Height = 40, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            caption.Children.Add(new TextBlock { Text = L.T("邮件小秘书"), FontFamily = MailTypography.Font, FontSize = 12,
                Margin = new Thickness(20, 0, 150, 0), VerticalAlignment = VerticalAlignment.Center });
            frame.Children.Add(caption);
            SetTitleBar(caption);
            AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
            AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
            if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.SetBorderAndTitleBar(true, true);
        }
        Grid.SetRow(layout, 1); frame.Children.Add(layout);
        Content = new ContentControl { Content = frame, FontFamily = MailTypography.Font, FontSize = 14,
            Language = L.Locale, UseLayoutRounding = true, IsTabStop = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        BindMailLogin(account, mailUsername, mailLoginSummary);
        account.TextChanged += (_, _) => {
            if (loadingMailboxes || loadingSettingsDrafts) return;
            CancelMainOAuthLogin();
            InferMainProviderFromAddress();
            UpdateOAuthControls();
        };
        mailProxy.Changed = CancelMainOAuthLogin;
        BuildLeft();
        Program.Trace("Left controls");
        BuildRight();
        Secondary(check);
        Program.Trace("Right controls");
        foreach (var text in new[] { pageTitle, reportCount, status, detail, migrationWarning })
            text.FontFamily = MailTypography.Font;
        foreach (var field in new Control[] { account, mailSecret, folder, provider, apiBase, model, summaryPrompt, harnessPath,
            apiKey, interval, search, sender, from, to, attachment, mailProvider, mailHost, mailPort,
            mailSecurity, mailAuth, oauthClientId, oauthTenant, oauthModeChoice, mailUsername, mailFolder, mailProxy.Mode, mailProxy.Host, mailProxy.Port })
        {
            field.FontFamily = MailTypography.Font;
            field.CornerRadius = new CornerRadius(4);
            field.BorderThickness = new Thickness(1);
        }
        foreach (var control in new Control[] { preview, toggle, check, startup, navigation, reports })
            control.FontFamily = MailTypography.Font;
        tray = new NativeTray(WinRT.Interop.WindowNative.GetWindowHandle(this),
            Path.Combine(AppContext.BaseDirectory, "assets", "mail.ico"), L.T("邮件小秘书"));
        ConfigureTrayCommands();
        tray.DoubleClick += (_, _) => DispatcherQueue.TryEnqueue(Restore);
        tray.BalloonTipClicked += (_, _) => DispatcherQueue.TryEnqueue(Restore);
        AppWindow.Closing += (_, e) =>
        {
            if (!exiting) { e.Cancel = true; DispatcherQueue.TryEnqueue(async () => await Guard(async () => { if (await ConfirmLeaveSettings(PageKey(currentPageIndex))) AppWindow.Hide(); })); }
        };
        L.FixtureHome = fixture;
        bridge = new Bridge(fixture);
        Program.Trace("Worker started");
        updateTimer = DispatcherQueue.CreateTimer();
        updateTimer.Interval = TimeSpan.FromMinutes(30);
        updateTimer.Tick += async (_, _) => await CheckUpdates(false);
        searchTimer = DispatcherQueue.CreateTimer();
        searchTimer.Interval = TimeSpan.FromMilliseconds(200);
        searchTimer.IsRepeating = false;
        searchTimer.Tick += async (_, _) => await Guard(async () => await Refresh());
        bridge.Event += ev => DispatcherQueue.TryEnqueue(() => { if (!exitRequested) HandleEvent(ev); });
        lifetime = new AppLifetime(AppContext.BaseDirectory, () => DispatcherQueue.TryEnqueue(async () => await Exit()), async () => {
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!DispatcherQueue.TryEnqueue(async () => {
                try { await bridge.Call("prepare_exit"); completed.TrySetResult(true); }
                catch { completed.TrySetResult(false); }
            })) return false;
            return await completed.Task;
        });
        L.Apply(Content as UIElement, reports, savedMailboxes);
        ApplyFeatureLabels();
        layout.Loaded += async (_, _) => await Initialize();
    }
    static TextBlock Note(string text) => new() { FontFamily = MailTypography.Font, Text = text, TextWrapping = TextWrapping.Wrap, Opacity = .7, FontSize = 12 };
    static void Secondary(Button button)
    {
        button.CornerRadius = new CornerRadius(4);
        button.Padding = new Thickness(12, 8, 12, 8);
        button.MinHeight = 34;
        void Update()
        {
            if (button.Style == (Style)Application.Current.Resources["AccentButtonStyle"]) return;
            if (Desktop.HighContrast) { button.ClearValue(Control.BackgroundProperty); button.ClearValue(Control.BorderBrushProperty); return; }
            var dark = button.ActualTheme == ElementTheme.Dark;
            button.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)15 : (byte)190, 255, 255, 255));
            button.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)25 : (byte)30,
                dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0));
        }
        button.Loaded += (_, _) => Update();
        button.ActualThemeChanged += (_, _) => Update();
    }
    static StackPanel Stack(params UIElement[] children)
    {
        var stack = new StackPanel { Spacing = 10 };
        foreach (var child in children) stack.Children.Add(child);
        return stack;
    }
    Button Action(string text, Func<Task> action)
    {
        var button = new Button { FontFamily = MailTypography.Font, Content = text };
        Secondary(button);
        button.Click += async (_, _) => { if (exitRequested) return; button.IsEnabled = false; try { await action(); } catch (Exception e) { if (!exitRequested) PresentError(e.Message); } finally { if (!exitRequested) button.IsEnabled = true; } };
        return button;
    }
    static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }
    static ScrollViewer Scroll(UIElement child) => new() { Content = child,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    static Grid SettingsPage(UIElement content, FrameworkElement actions)
    {
        var page = new Grid { RowSpacing = 10 };
        page.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        page.Children.Add(Scroll(content));
        Grid.SetRow(actions, 1); page.Children.Add(actions);
        return page;
    }
    static Border Card(UIElement content, double padding = 18, bool userMessage = false)
    {
        var card = new Border { Child = content, Padding = new Thickness(padding),
            CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1) };
        void Update()
        {
            var dark = card.ActualTheme == ElementTheme.Dark;
            var background = System.Drawing.SystemColors.Window;
            var foreground = System.Drawing.SystemColors.WindowText;
            card.Background = new SolidColorBrush(Desktop.HighContrast
                ? Windows.UI.Color.FromArgb(background.A, background.R, background.G, background.B)
                : userMessage ? Windows.UI.Color.FromArgb(dark ? (byte)41 : (byte)26, 0, 122, 255)
                : Windows.UI.Color.FromArgb(dark ? (byte)13 : (byte)179, 255, 255, 255));
            card.BorderBrush = new SolidColorBrush(Desktop.HighContrast
                ? Windows.UI.Color.FromArgb(foreground.A, foreground.R, foreground.G, foreground.B)
                : Windows.UI.Color.FromArgb(dark ? (byte)25 : (byte)15, 0, 0, 0));
        }
        card.Loaded += (_, _) => Update();
        card.ActualThemeChanged += (_, _) => Update();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => card.DispatcherQueue.TryEnqueue(() =>
        {
            if (card.XamlRoot != null) Update();
        });
        Update();
        return card;
    }
    static TextBlock Heading(string text) => new() { FontFamily = MailTypography.Font, Text = text, FontSize = 18,
        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    void ShowPage(int index)
    {
        reportPage.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
        mailPage.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
        aiPage.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        generalPage.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
        mailAgentPage.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;
        pageTitle.Text = index == 0 ? L.T("邮件报告") : index == 1 ? L.T("邮箱与检查") : index == 2 ? L.T("AI 服务") : index == 4 ? AgentLabel : L.T("通用设置");
    }
    void SelectWorkspacePage(int page) => navigation.SelectedItem = navigation.Items.OfType<ListViewItem>()
        .First(item => item.Tag is int index && index == page);

    static StackPanel ButtonLabel(Symbol icon, string text) => Row(
        new SymbolIcon(icon) { Width = 16, Height = 16 },
        new TextBlock { Text = text, FontFamily = MailTypography.Font, VerticalAlignment = VerticalAlignment.Center });

    void RefreshServiceButtons()
    {
        void Label(Button button, Symbol icon, string text)
        {
            button.Content = ButtonLabel(icon, text);
            ToolTipService.SetToolTip(button, text);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, text);
        }
        Label(toggle, running ? Symbol.Pause : Symbol.Play, L.T(running ? "暂停监听" : "开始监听"));
        Label(notificationToggle, notificationsEnabled ? Symbol.Volume : Symbol.Mute, L.T(notificationsEnabled ? "暂停系统通知" : "开启系统通知"));
        Label(check, Symbol.Refresh, L.T("立即检查"));
    }

    void BuildLeft()
    {
        void NavigationColors()
        {
            var dark = navigation.ActualTheme == ElementTheme.Dark;
            var fill = new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)38 : (byte)22, 0, 95, 184));
            var hover = new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)26 : (byte)15, 0, 95, 184));
            foreach (var key in new[] { "ListViewItemBackgroundSelected", "ListViewItemBackgroundSelectedPointerOver", "ListViewItemBackgroundSelectedPressed" })
                navigation.Resources[key] = Desktop.HighContrast
                    ? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 95, 184)) : fill;
            navigation.Resources["ListViewItemBackgroundPointerOver"] = hover;
        }
        NavigationColors();
        navigation.ActualThemeChanged += (_, _) => NavigationColors();
        var brand = Row(new SymbolIcon(Symbol.Mail) { Margin = new Thickness(4, 0, 0, 0) },
            new TextBlock { FontFamily = MailTypography.Font, Text = L.T("邮件小秘书"), FontSize = 17, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center });
        foreach (var (page, source, symbol) in new[] { (0, "邮件报告", Symbol.Mail), (4, "小秘书", Symbol.Message),
            (1, "邮箱与检查", Symbol.Mail), (2, "AI 服务", Symbol.Message), (3, "通用设置", Symbol.Setting) })
        {
            var indicator = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 95, 184)),
                Opacity = 0, VerticalAlignment = VerticalAlignment.Center };
            var label = new TextBlock { FontFamily = MailTypography.Font, Text = source == "小秘书" ? AgentLabel : L.T(source), VerticalAlignment = VerticalAlignment.Center };
            navigationLabels.Add((source, label));
            var item = new ListViewItem { Tag = page, Content = Row(indicator, new SymbolIcon(symbol) { Width = 20 }, label),
                Padding = new Thickness(8, 10, 10, 10), CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 2, 0, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
            navigation.SelectionChanged += (_, _) => indicator.Opacity = item.IsSelected ? 1 : 0;
            navigation.Items.Add(item);
        }
        var footer = Stack(Action(L.T("打开报告文件夹"), async () =>
        {
            var config = await bridge.Call("config"); var path = JsonText(config, "output_dir");
            Directory.CreateDirectory(path); Open(path);
        }), Action(L.T("退出邮件小秘书"), Exit), Note(L.T("无新邮件，不调用 AI。")));
        navigation.SelectionChanged += async (_, _) => {
            if ((navigation.SelectedItem as ListViewItem)?.Tag is not int page) return;
            if (initialized) await Guard(() => NavigateSettings(page));
            else { currentPageIndex = page; ShowPage(page); }
        };
        var sidebar = new Grid { Padding = new Thickness(12, 12, 12, 16), RowSpacing = 16 };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.Children.Add(brand);
        Grid.SetRow(navigation, 1); sidebar.Children.Add(navigation);
        Grid.SetRow(footer, 2); sidebar.Children.Add(footer);
        var shell = new Grid { RowSpacing = 12 };
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        status.FontSize = 12;
        status.Opacity = .72;
        detail.FontSize = 12; detail.Opacity = .7;
        var service = new Grid { ColumnSpacing = 16 };
        service.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        service.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var serviceText = Stack(pageTitle, status);
        serviceText.Spacing = 3;
        service.Children.Add(serviceText);
        foreach (var button in new[] { toggle, notificationToggle, check }) {
            Secondary(button);
            button.MinWidth = 42;
            button.Height = 34;
            button.Padding = new Thickness(10, 4, 10, 4);
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        RefreshServiceButtons();
        var serviceActions = Row(toggle, notificationToggle, check); serviceActions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(serviceActions, 1); service.Children.Add(serviceActions);
        shell.Children.Add(service);
        var feedback = Stack(detail, migrationWarning); feedback.Spacing = 4;
        Grid.SetRow(feedback, 1); shell.Children.Add(feedback);
        Grid.SetRow(pages, 2); shell.Children.Add(pages);
        pages.Padding = new Thickness(0);
        pages.Children.Add(reportPage); pages.Children.Add(mailPage); pages.Children.Add(aiPage); pages.Children.Add(generalPage); pages.Children.Add(mailAgentPage);
        BuildMailAgent();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(188) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sidebarSurface = new Border { Child = sidebar, BorderThickness = new Thickness(0, 0, 1, 0) };
        void UpdateSidebarSurface()
        {
            if (Desktop.HighContrast) {
                sidebarSurface.Background = null;
                sidebarSurface.BorderBrush = null;
                return;
            }
            var dark = sidebarSurface.ActualTheme == ElementTheme.Dark;
            sidebarSurface.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)13 : (byte)76, 255, 255, 255));
            sidebarSurface.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(dark ? (byte)22 : (byte)16,
                dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0, dark ? (byte)255 : (byte)0));
        }
        sidebarSurface.Loaded += (_, _) => UpdateSidebarSurface();
        sidebarSurface.ActualThemeChanged += (_, _) => UpdateSidebarSurface();
        layout.Children.Add(sidebarSurface);
        var main = new Border { Child = shell, Padding = new Thickness(20, 16, 20, 16) };
        Grid.SetColumn(main, 1); layout.Children.Add(main);
        provider.Items.Add(L.T("API · 无需安装 Codex")); provider.Items.Add(L.T("Codex · 已安装并登录")); provider.Items.Add(L.T("DeepSeek Harness · 使用已安装的应用"));
        mailSecurity.Items.Add("SSL/TLS"); mailSecurity.Items.Add("STARTTLS"); mailSecurity.SelectedIndex = 0;
        mailAuth.Items.Add("password"); mailAuth.Items.Add("oauth2"); mailAuth.SelectedIndex = 0;
        oauthModeChoice.Items.Add(L.T("浏览器登录")); oauthModeChoice.Items.Add(L.T("手动访问令牌"));
        oauthModeChoice.SelectedIndex = 0;
        oauthModeChoice.SelectionChanged += (_, _) => {
            if (changingLanguage || loadingMailboxes || loadingSettingsDrafts) return;
            CancelMainOAuthLogin();
            managedMailCredential = "";
            mailSecret.Password = "";
            UpdateOAuthControls(); RefreshSettingsDirty();
        };
        mailProvider.SelectionChanged += (_, _) =>
        {
            CancelMainOAuthLogin();
            if (changingLanguage || loadingMailboxes || loadingSettingsDrafts || mailProvider.SelectedIndex < 0 || mailProvider.SelectedIndex >= mailPresets.Count) return;
            if (!settingProviderProgrammatically) providerExplicitlySelected = true;
            var preset = mailPresets[mailProvider.SelectedIndex];
            var presetId = JsonText(preset, "id");
            loadingMailboxes = true;
            try {
                managedMailCredential = ""; mailSecret.Password = "";
                oauthModeChoice.SelectedIndex = 0;
                if (presetId != "custom") {
                    mailHost.Text = JsonText(preset, "host");
                    mailPort.Text = "993"; mailSecurity.SelectedIndex = 0;
                    mailAuth.SelectedIndex = SupportsManagedOAuth(presetId) || JsonText(preset, "mail_auth") == "oauth2" ? 1 : 0;
                } else if (settingProviderProgrammatically) {
                    mailHost.Text = "";
                    mailAuth.SelectedIndex = 0;
                }
                oauthClientId.Text = OAuthApplicationCredentials.ClientId(presetId); oauthTenant.Text = "common";
            }
            finally { loadingMailboxes = false; }
            UpdateOAuthControls(); RefreshSettingsDirty();
        };
        updateButton = Action(L.T("检查更新"), () => CheckUpdates(true));
        updateFallbackButton = Action(L.T("前往 GitHub 下载最新版"), () => {
            Open(UpdateClient.LatestReleaseUrl);
            return Task.CompletedTask;
        });
        updateFallbackButton.Visibility = Visibility.Collapsed;
        mailSaveButton = Action(L.T("保存邮箱设置"), SaveMail);
        aiSaveButton = Action(L.T("保存 AI 设置"), SaveAI);
        mailSaveButton.Style = aiSaveButton.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        oauthLoginButton = OAuthLoginButton(SignInMainMailbox);
        UpdateOAuthControls();
        var advanced = Stack(Row(mailPort, mailSecurity), mailUsername, mailLoginSummary, mailFolder, readAllMail,
            Note(L.T("关闭时只读取上方指定的文件夹；开启后动态读取此邮箱的所有可读取文件夹。仍遵守“不总结垃圾邮件”设置。")),
            mailProxy.Panel); advanced.Visibility = Visibility.Collapsed;
        savedMailboxes.SelectionChanged += (_, _) => {
            if (changingLanguage || loadingMailboxes || loadingSettingsDrafts || savedMailboxes.SelectedIndex < 0) return;
            CancelMainOAuthLogin();
            var selected = savedMailboxes.SelectedIndex; StoreMailboxDraft(); ShowMailboxDraft(selected);
        };
        mailPage.Children.Add(SettingsPage(Stack(
            Card(Stack(Heading(L.T("管理邮箱")), savedMailboxes,
                Row(Action(L.T("添加邮箱"), AddMailboxDraft), Action(L.T("启用／暂停此邮箱"), ToggleMailboxDraft), Action(L.T("移除此邮箱"), RemoveMailboxDraft)),
                mailProvider, account, mailHost,
                oauthModeChoice, mailSecret, CredentialHelp(SelectedMainProviderId),
                oauthPermissionNote, oauthConfigurationNotice, oauthLoginButton, gmailAiConsent, gmailAiConsentNote,
                Action(L.T("高级连接与代理选项"), () => { advanced.Visibility = advanced.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; return Task.CompletedTask; }), advanced,
                Note(L.T("Gmail 浏览器登录无需开启 IMAP；Outlook／Microsoft 365 浏览器登录需要开启 IMAP。其他邮箱按服务商要求使用密码或客户端授权码。")),
                Action(L.T("测试邮箱连接"), () => TestSavedSettings("mail")),
                Note(L.T("邮箱的添加、移除、启用及连接修改会在保存本页后一起生效。")))),
            BuildSenderPolicy(),
            Card(Stack(Heading(AT("检查与报告", "Checks and reports", "Comprobaciones e informes")), interval, Action(L.T("打开运行记录"), ShowRuntimeLog))),
            HistoryBackfillCard()), SettingsSaveBar("mail", mailSaveButton)));
        var apiSettings = Stack(apiBase, model, apiKey);
        var codexSettings = Stack(codexPath, Row(
            Action(L.T("查找 Codex"), async () => { var found = await Call("codex_detect", new { }); codexPath.Text = found.GetString() ?? ""; }),
            Action(L.T("浏览 Codex……"), PickCodex)));
        var harnessSettings = Stack(harnessPath, Row(
            Action(L.T("检测 Harness"), async () => { var found = await Call("harness_detect", new { path = harnessPath.Text }); harnessPath.Text = found.GetString() ?? ""; }),
            Action(L.T("浏览 Harness……"), PickHarness)));
        var codexModelFields = Stack(codexModelChoice, codexEffortChoice, Action(AT("刷新模型列表", "Refresh models", "Actualizar modelos"), RefreshCodexModels), codexModelsStatus);
        var cliSettings = Stack(codexModelFields, cliModel, cliReasoning,
            Note(AT("留空使用工具默认设置。", "Leave blank to use the tool defaults.", "Deja estos campos en blanco para usar la configuración predeterminada.")));
        void SelectAiFields(bool changed = false)
        {
            if (changed) cliReasoning.Text = "";
            apiSettings.Visibility = provider.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            codexSettings.Visibility = provider.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            harnessSettings.Visibility = provider.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            cliSettings.Visibility = provider.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
            codexModelFields.Visibility = provider.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
            cliModel.Visibility = cliReasoning.Visibility = provider.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (changed || provider.SelectedIndex != 1) {
                updatingCodexChoices = true;
                SyncCodexEfforts();
                updatingCodexChoices = false;
            }
            if (provider.SelectedIndex == 1) _ = Guard(RefreshCodexModels);
        }
        codexPath.LostFocus += (_, _) => { if (provider.SelectedIndex == 1) _ = Guard(RefreshCodexModels); };
        provider.SelectionChanged += (_, _) => SelectAiFields(changed: true);
        SelectAiFields();
        aiPage.Children.Add(SettingsPage(Stack(
            Card(Stack(Heading(L.T("选择您喜欢的 AI")), provider, apiSettings, codexSettings, harnessSettings, cliSettings,
                Note(L.T("来信及可读取的附件文字交给所选 AI，整理为六项报告。Harness 使用用户已安装的应用及其登录、模型配置，不捆绑或下载运行时。请先在 Harness 中配置；测试连接会发送少量文字。")),
                Action(L.T("测试 AI 连接"), () => TestSavedSettings("ai")))),
            UsageSettingsCard(),
            Card(Stack(Heading(L.T("总结提示词")),
            summaryPrompt, Row(summaryPromptReset = Action(L.Bootstrap("恢复默认", "Restore default", "Restablecer valor predeterminado"), ResetSummaryPrompt)),
            summaryPromptDescription = Note(L.Bootstrap("留空使用内置默认提示词；自定义内容会作为补充要求，并与六项报告格式一起发送给 AI。",
                "Leave blank to use the built-in prompt. Custom text is added as extra instructions and sent with the six-section report format.",
                "Déjalo en blanco para usar las instrucciones predeterminadas. El texto personalizado se agrega como requisito adicional junto con el formato de seis secciones.")))),
            Card(Stack(Heading(AgentLabel), Action(AT("记忆与指令", "Memory & instructions", "Memoria e instrucciones"), ShowAgentNotes), agentAutoWeb, AgentApprovalList())),
            Card(Stack(Heading(L.T("对邮件提问")), chatEnterToSendSetting))), SettingsSaveBar("ai", aiSaveButton)));
        var generalSave = Action(L.T("保存设置"), () => SaveSettingsPage("general")); generalSave.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        generalPage.Children.Add(SettingsPage(Stack(
            Card(Stack(Heading(L.T("界面语言")), languageChoice, Note(L.T("语言选择在保存本页后生效。")))),
            Card(Stack(Heading(L.T("报告保存位置")), folder, Action(L.T("浏览……"), PickFolder))),
            Card(Stack(Heading(AT("启动与运行", "Startup and background operation", "Inicio y funcionamiento en segundo plano")), startup)),
            NotificationSettingsCard(), DiagnosticsCard(),
            Card(Stack(Heading(L.T("软件更新")), Note(L.T("当前版本：" + UpdateClient.InstalledVersion)),
                Row(updateButton, backgroundUpdateProgress, backgroundUpdateOpen), updateStatus, updateFallbackButton,
                Note(L.T("每小时自动检查更新；仅提示下载，不会自动安装。")))),
            Card(Stack(Heading(L.T("帮助")), Row(Action(L.T("使用指南"), OpenQuickStartGuide), Action(L.T("如何获取授权码？"), OpenAccountGuide)))),
            Card(Stack(Heading(L.T("卸载")), Action(L.T("卸载邮件小秘书……"), LaunchInstalledUninstaller)))),
            SettingsSaveBar("general", generalSave)));
        BindSettingsDrafts();
        backgroundUpdateOpen.Click += async (_, _) => await Guard(async () => { if (pendingUpdate != null) await ShowUpdateDownload(pendingUpdate); });
        notificationToggle.Click += async (_, _) => await Guard(async () => { notificationToggle.IsEnabled = false; try { await SaveNotificationPreferences(!notificationsEnabled); } finally { notificationToggle.IsEnabled = true; } });
        toggle.Click += async (_, _) => await Guard(ToggleService);
        check.Click += async (_, _) => await Guard(async () =>
        {
            check.IsEnabled = false;
            ClearAllRecurringErrors();
            try { await Call("check"); } catch { if (!exitRequested) check.IsEnabled = true; throw; }
        });
        languageChoice.Items.Add("简体中文"); languageChoice.Items.Add("English"); languageChoice.Items.Add("Español"); languageChoice.Items.Add("Chinglish（英格力士）");
        languageChoice.SelectedIndex = L.LanguageIndex(L.Code);
        languageChoice.SelectionChanged += async (_, _) => {
            if (changingLanguage || !initialized) return;
            RefreshSettingsDirty();
        };
        ShowPage(0);
    }
    void BuildRight()
    {
        var pane = reportPage;
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        attachment.Items.Add(L.T("全部")); attachment.Items.Add(L.T("有附件")); attachment.Items.Add(L.T("无附件")); attachment.SelectedIndex = 0;
        var filterRow = new Grid { ColumnSpacing = 8 };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < 3; i++) filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var reset = Action(L.T("重置"), async () => {
            appliedReportQuery = search.Text = sender.Text = ""; from.Date = to.Date = null; attachment.SelectedIndex = 0;
            await Refresh();
        });
        var knownSender = KnownSenderButton();
        foreach (var control in new FrameworkElement[] { knownSender, reset }) control.VerticalAlignment = VerticalAlignment.Bottom;
        filterRow.Children.Add(sender);
        Grid.SetColumn(knownSender, 1); filterRow.Children.Add(knownSender);
        Grid.SetColumn(attachment, 2); filterRow.Children.Add(attachment);
        Grid.SetColumn(reset, 3); filterRow.Children.Add(reset);
        var dates = Row(from, to);
        reportFilters = Stack(filterRow, dates);
        reportFilters.Visibility = Visibility.Collapsed;
        var toolbar = new Grid { ColumnSpacing = 6 };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.Children.Add(search);
        reportSearchButton = Action(AT("搜索", "Search", "Buscar"), ApplyReportSearch);
        Secondary(reportSearchButton);
        Grid.SetColumn(reportSearchButton, 1); toolbar.Children.Add(reportSearchButton);
        filterButton = new Button { FontFamily = MailTypography.Font, Content = Row(new SymbolIcon(Symbol.Filter) { Width = 16 },
            new TextBlock { FontFamily = MailTypography.Font, Text = L.T("筛选") }) };
        filterButton.Click += (_, _) => reportFilters.Visibility = reportFilters.Visibility == Visibility.Visible
            ? Visibility.Collapsed : Visibility.Visible;
        Secondary(filterButton);
        Grid.SetColumn(filterButton, 2); toolbar.Children.Add(filterButton);
        Grid.SetColumn(reportCount, 3); toolbar.Children.Add(reportCount);
        multiSummaryButton = Action(L.Bootstrap("多选总结", "Summarize selected", "Resumir selección"), MultiSummary);
        reportTree.Checked += async (_, _) => {
            var selected = SelectedReport;
            reportTreePath.Clear();
            if (selected != null) {
                if (selected.is_multi_summary) reportTreePath.AddRange(new[] { MultiSummaryTreeKey, selected.day });
                else reportTreePath.AddRange(new[] { ReportAccount(selected), selected.day, ReportSender(selected) });
            }
            RenderReportRows(selected?.path);
            if (initialized) await Guard(async () => { await bridge.Call("report_view", new { report_tree = true }); });
        };
        reportTree.Unchecked += async (_, _) => {
            var selected = SelectedReport?.path; reportTreePath.Clear(); RenderReportRows(selected);
            if (initialized) await Guard(async () => { await bridge.Call("report_view", new { report_tree = false }); });
        };
        pane.Children.Add(Stack(toolbar, reportFilters));
        var reading = new Grid { ColumnSpacing = 10 };
        reading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        reading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        reports.BorderThickness = new Thickness(0);
        reportTreeUp = Action(L.T("上一级"), () => {
            if (reportTreePath.Count > 0) reportTreePath.RemoveAt(reportTreePath.Count - 1);
            RenderReportRows(); return Task.CompletedTask;
        });
        var reportBrowser = new Grid { RowSpacing = 6 };
        reportFolderScroll.Content = reportFolderRows;
        reportBrowser.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        reportBrowser.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        reportPathScroll = new ScrollViewer { Content = reportBreadcrumb,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled };
        reportFolderHeader = new Grid { ColumnSpacing = 8 };
        reportFolderHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        reportFolderHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        reportFolderHeader.Children.Add(reportTreeUp);
        Grid.SetColumn(reportCurrentFolder, 1); reportFolderHeader.Children.Add(reportCurrentFolder);
        reportBatchButton = new Button { Content = AT("批量操作", "Batch actions", "Acciones en lote") + " ▾" };
        batchDeleteReport = new MenuFlyoutItem { Text = DeleteReportLabel };
        batchTrashOriginal = new MenuFlyoutItem { Text = TrashOriginalLabel };
        batchExportMail = new MenuFlyoutItem { Text = ExportMailLabel };
        batchExportMail.Click += async (_, _) => await Guard(ExportSelectedMail);
        batchDeleteReport.Click += async (_, _) => await Guard(() => ExecuteReportBatch(false));
        batchTrashOriginal.Click += async (_, _) => await Guard(() => ExecuteReportBatch(true));
        var batchMenu = new MenuFlyout();
        batchMenu.Items.Add(batchExportMail);
        batchMenu.Items.Add(batchDeleteReport);
        batchMenu.Items.Add(batchTrashOriginal);
        reportBatchButton.Flyout = batchMenu;
        selectAllReports = Action(AT("全选", "Select all", "Seleccionar todo"), () => {
            var select = batchReportPaths.Count != batchReportChecks.Count;
            changingBatchChecks = true;
            try {
                batchReportPaths.Clear();
                untrashableSelectedCount = 0;
                foreach (var pair in batchReportChecks) {
                    pair.Value.IsChecked = select;
                    if (select) batchReportPaths.Add(pair.Key);
                }
                if (select) untrashableSelectedCount = untrashableBatchPaths.Count;
            } finally { changingBatchChecks = false; }
            UpdateReportBatchToolbar();
            return Task.CompletedTask;
        });
        finishReportBatch = Action(AT("完成", "Done", "Listo"), () => {
            if (!reportBatchBusy) {
                reportBatchMode = false;
                batchReportPaths.Clear();
                RenderReportRows(SelectedReport?.path);
            }
            return Task.CompletedTask;
        });
        reportBrowser.Children.Add(Stack(Row(reportTree, multiSummaryButton, selectAllReports, reportBatchButton, finishReportBatch), reportPathScroll, reportFolderHeader));
        Grid.SetRow(reports, 1); reportBrowser.Children.Add(reports);
        Grid.SetRow(reportFolderScroll, 1); reportBrowser.Children.Add(reportFolderScroll);
        reading.Children.Add(Card(reportBrowser, 6));
        RenderReportRows();
        var article = new Grid { RowSpacing = 8 };
        article.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        article.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var articleTools = Stack(Heading(L.T("邮件报告")), Row(Action(L.T("打开报告"), () =>
            { if (SelectedReport is Report report) Open(report.path); return Task.CompletedTask; }), retryReport, Action(L.T("回复"), ReplyDraft), Action(L.T("原文"), ShowOriginalMail), Action(OriginalLabel("链接", "Links", "Enlaces"), ShowMailLinks), Action(L.T("复制原文"), CopyOriginalMail), conversationProgress));
        articleTools.Spacing = 6;
        article.Children.Add(articleTools);
        preview.BorderThickness = new Thickness(0);
        preview.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        preview.FontSize = 14;
        preview.ContentPadding = new Thickness(0);
        var conversation = BuildReportConversation(); Grid.SetRow(conversation, 1); article.Children.Add(conversation);
        var articleCard = Card(article, 12); Grid.SetColumn(articleCard, 1); reading.Children.Add(articleCard);
        Grid.SetRow(reading, 1); pane.Children.Add(reading);
        ScrollViewer.SetVerticalScrollBarVisibility(preview, ScrollBarVisibility.Auto);
        reports.SelectionChanged += async (_, _) => await Guard(async () =>
        {
            if (relabelingReportRows || reportBatchMode) return;
            var generation = ++previewGeneration;
            preview.Text = "";
            ResetConversation();
            if (SelectedReport is Report report)
            {
                var result = await bridge.Call("read_report", new { path = report.path });
                if (!exitRequested && generation == previewGeneration) {
                    preview.Show(result.GetString() ?? "", Path.GetExtension(report.path).Equals(".md", StringComparison.OrdinalIgnoreCase));
                    await LoadConversation(report.path, generation);
                }
            }
        });
        void QueueReportRefresh()
        {
            if (initialized && !exitRequested) { searchTimer.Stop(); searchTimer.Start(); }
        }
        search.KeyDown += async (_, e) => {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            await Guard(ApplyReportSearch);
        };
        sender.TextChanged += (_, _) => QueueReportRefresh();
        from.DateChanged += (_, _) => QueueReportRefresh();
        to.DateChanged += (_, _) => QueueReportRefresh();
        attachment.SelectionChanged += (_, _) => QueueReportRefresh();
    }
    void SetUpdateCheckStatus(string text, bool failed = false)
    {
        updateStatus.Text = text;
        updateFallbackButton.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
    }
    readonly UpdateProgress backgroundUpdateProgress = new() { Visibility = Visibility.Collapsed, Width = 160 };
    readonly Button backgroundUpdateOpen = new() { Content = L.T("查看下载"), Visibility = Visibility.Collapsed };
    bool updateDialogOpen;
    ContentDialog? downloadDialog;
    async Task ShowUpdateDownload(UpdateRelease release)
    {
        if (activeDownload == null) return;
        if (updateDialogOpen || VisualTreeHelper.GetOpenPopupsForXamlRoot(layout.XamlRoot).Count > 0) return;
        updateDialogOpen = true;
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot, Title = L.T("发现新版本：") + release.Version,
            Content = activeDownload.Content, CloseButtonText = L.T("稍后"), DefaultButton = ContentDialogButton.Close };
        downloadDialog = dialog;
        try { await dialog.ShowAsync(); }
        finally { dialog.Content = null; downloadDialog = null; updateDialogOpen = false; }
        // Dismissing the window does not cancel or dispose the background transfer.
    }
    async Task CheckUpdates(bool manual)
    {
        if (exitRequested || testResult != null || updateBusy) return;
        if (!manual && VisualTreeHelper.GetOpenPopupsForXamlRoot(layout.XamlRoot).Count > 0) return;
        if (activeDownload != null && pendingUpdate != null) { if (manual) await ShowUpdateDownload(pendingUpdate); return; }
        updateBusy = true; updateButton.IsEnabled = false;
        SetUpdateCheckStatus(L.T("正在检查更新…"));
        try {
            var release = manual ? await updates.Check(true) : pendingUpdate ?? await updates.Check(false);
            if (exitRequested) return;
            if (release == null) { SetUpdateCheckStatus(L.T("当前已是最新版本。")); return; }
            pendingUpdate = release;
            SetUpdateCheckStatus(L.T("发现新版本：") + release.Version);
            activeDownload = new UpdateDownloadView(release,
                new UpdateDownload(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BensonMail", "update-cache")),
                async (verified, installCancellation) => {
                    if (testResult != null) throw new InvalidOperationException("Tests cannot launch installers.");
                    if (SettingsDirty(PageKey(currentPageIndex))) throw new InvalidOperationException(L.T("请先保存或放弃当前页面的修改，再安装更新。"));
                    var prepared = await bridge.Call("prepare_exit");
                    try {
                        installCancellation.ThrowIfCancellationRequested();
                        await UpdateDownload.VerifyBeforeInstall(verified, installCancellation);
                        using var installer = await UpdateInstall.Start(verified, AppContext.BaseDirectory, L.Code, Environment.ProcessId, installCancellation);
                    }
                    catch {
                        await bridge.Call("resume_after_exit_cancel", new { resume = prepared.GetProperty("resume").GetBoolean() });
                        throw;
                    }
                    await Exit();
                });
            activeDownload.ConfirmInstall = async () => {
                downloadDialog?.Hide();
                while (updateDialogOpen || VisualTreeHelper.GetOpenPopupsForXamlRoot(layout.XamlRoot).Count > 0) {
                    if (exitRequested) return false;
                    await Task.Delay(100);
                }
                if (exitRequested) return false;
                var confirmation = new ContentDialog { XamlRoot = layout.XamlRoot,
                    Title = L.T("是否现在安装并重启？"),
                    Content = L.T("更新已下载并通过校验。安装时将退出应用，完成后重新打开。"),
                    PrimaryButtonText = L.T("安装并重启"), CloseButtonText = L.T("稍后"),
                    DefaultButton = ContentDialogButton.Primary };
                return await confirmation.ShowAsync() == ContentDialogResult.Primary;
            };
            activeDownload.Failed += message => PresentError(message);
            activeDownload.Changed += () => {
                if (exitRequested || activeDownload == null) return;
                backgroundUpdateProgress.Visibility = activeDownload.Busy || activeDownload.Verified != null ? Visibility.Visible : Visibility.Collapsed;
                backgroundUpdateProgress.Value = activeDownload.Bar.Value;
                backgroundUpdateProgress.IsIndeterminate = activeDownload.Bar.IsIndeterminate;
                updateStatus.Text = activeDownload.Status.Text;
                backgroundUpdateOpen.Visibility = Visibility.Visible;
                backgroundUpdateOpen.Content = L.T(activeDownload.Verified != null ? "安装更新" : "查看下载");
            };
            await updates.MarkSeen(release.Version);
        }
        catch (Exception error) {
            if (!exitRequested) {
                var failure = L.T("检查更新失败：") + UpdateTransport.ErrorDetails(error, L.Code);
                SetUpdateCheckStatus(failure, failed: true); PresentError(failure, manual ? null : "update_check");
            }
        }
        finally { updateBusy = false; if (!exitRequested) updateButton.IsEnabled = true; }
        if (activeDownload != null && pendingUpdate != null) await ShowUpdateDownload(pendingUpdate);
    }
    string SelectedMainProviderId() => mailProvider.SelectedIndex >= 0 && mailProvider.SelectedIndex < mailPresets.Count
        ? JsonText(mailPresets[mailProvider.SelectedIndex], "id") : "custom";
    static bool SupportsManagedOAuth(string provider) => provider is "gmail" or "outlook";
    static string DetectOAuthMailboxProvider(string address)
    {
        var text = address.Trim();
        var at = text.LastIndexOf('@');
        return at <= 0 ? "" : text[(at + 1)..].ToLowerInvariant() switch {
            "gmail.com" or "googlemail.com" => "gmail",
            "outlook.com" or "hotmail.com" or "live.com" or "msn.com" => "outlook",
            "163.com" => "163",
            "126.com" => "126",
            "yeah.net" => "yeah",
            "qq.com" or "foxmail.com" => "qq",
            "icloud.com" or "me.com" or "mac.com" => "icloud",
            "yahoo.com" or "ymail.com" or "rocketmail.com" => "yahoo",
            _ => ""
        };
    }
    sealed record OAuthMailboxBinding(string Provider, string Email, string ClientId, string Tenant)
    {
        internal string OAuthProvider => Provider == "gmail" ? "google" : "microsoft";
    }
    static string OAuthTenantName(string value) => string.IsNullOrWhiteSpace(value) ? "common" : value.Trim().ToLowerInvariant();
    static OAuthMailboxBinding OAuthBinding(string provider, string email, string clientId, string tenant) =>
        new(provider, email.Trim().ToLowerInvariant(), clientId.Trim(), provider == "outlook" ? OAuthTenantName(tenant) : "common");
    OAuthMailboxBinding MainOAuthBinding() => OAuthBinding(SelectedMainProviderId(), account.Text,
        OAuthApplicationCredentials.ClientId(SelectedMainProviderId()), "common");
    bool MainManagedOAuth => SupportsManagedOAuth(SelectedMainProviderId()) && oauthModeChoice.SelectedIndex == 0;
    void UpdateOAuthControls()
    {
        var providerId = SelectedMainProviderId();
        var supportsOAuth = SupportsManagedOAuth(providerId);
        var managed = supportsOAuth && oauthModeChoice.SelectedIndex == 0;
        var wasLoading = loadingMailboxes;
        loadingMailboxes = true;
        try {
            mailAuth.SelectedIndex = supportsOAuth ? 1 : 0;
            oauthClientId.Text = OAuthApplicationCredentials.ClientId(providerId);
            oauthTenant.Text = "common";
        }
        finally { loadingMailboxes = wasLoading; }
        if (!managed || !IsManagedOAuthBundle(managedMailCredential, MainOAuthBinding())) managedMailCredential = "";
        oauthModeChoice.Visibility = supportsOAuth ? Visibility.Visible : Visibility.Collapsed;
        mailAuth.Visibility = Visibility.Collapsed;
        oauthClientId.Visibility = oauthTenant.Visibility = Visibility.Collapsed;
        mailSecret.Visibility = !supportsOAuth || !managed ? Visibility.Visible : Visibility.Collapsed;
        mailSecret.Header = supportsOAuth && !managed ? L.T("OAuth2 访问令牌") : L.T("应用专用密码/授权码（不是登录密码）");
        oauthPermissionNote.Visibility = managed ? Visibility.Visible : Visibility.Collapsed;
        gmailAiConsent.Visibility = providerId == "gmail" ? Visibility.Visible : Visibility.Collapsed;
        gmailAiConsentNote.Visibility = providerId == "gmail" ? Visibility.Visible : Visibility.Collapsed;
        var clientConfigured = !string.IsNullOrWhiteSpace(MainOAuthBinding().ClientId);
        oauthConfigurationNotice.Visibility = managed && !clientConfigured ? Visibility.Visible : Visibility.Collapsed;
        if (oauthLoginButton is not null) {
            var binding = MainOAuthBinding();
            var savedId = SelectedMailboxDraftId;
            var authorized = managed && (managedMailCredential.Length > 0 ||
                (savedId.Length > 0 && mailboxProfiles.Any(profile => JsonText(profile, "id") == savedId &&
                    JsonText(profile, "oauth_mode") == "managed" &&
                    OAuthBinding(JsonText(profile, "mail_provider"), JsonText(profile, "account"),
                        JsonText(profile, "oauth_client_id"), JsonText(profile, "oauth_tenant")) == binding)));
            oauthLoginButton.Visibility = managed ? Visibility.Visible : Visibility.Collapsed;
            oauthLoginButton.Content = mainOAuthSigningIn ? L.T("等待浏览器授权…") : authorized && providerId == "gmail"
                ? AT("授权移动邮件到垃圾箱", "Authorize moving mail to Trash", "Autorizar mover correos a la papelera") : authorized ? L.T("已授权")
                : providerId == "gmail" ? L.T("使用 Google 登录") : L.T("使用 Microsoft 登录");
            oauthLoginButton.Tag = authorized && providerId == "gmail";
            oauthLoginButton.IsEnabled = managed && (!authorized || providerId == "gmail") && clientConfigured && account.Text.Contains('@') && !mainOAuthSigningIn;
        }
    }
    void InferMainProviderFromAddress()
    {
        if (providerExplicitlySelected || mailPresets.Count == 0) return;
        var inferred = DetectOAuthMailboxProvider(account.Text);
        if (inferred.Length == 0 && !SupportsManagedOAuth(SelectedMainProviderId())) return;
        if (inferred.Length == 0) inferred = "custom";
        var index = mailPresets.FindIndex(p => JsonText(p, "id") == inferred);
        if (index < 0 || mailProvider.SelectedIndex == index) return;
        settingProviderProgrammatically = true;
        try { mailProvider.SelectedIndex = index; }
        finally { settingProviderProgrammatically = false; }
        UpdateOAuthControls();
    }
    Button OAuthLoginButton(Func<Task> login)
    {
        var button = Action(L.T("使用 OAuth 登录"), login);
        button.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        button.Visibility = Visibility.Collapsed;
        return button;
    }
    static async Task<string> RunOAuthSignIn(OAuthMailboxBinding binding,
        OAuthMailboxProxy proxy, CancellationToken cancellationToken, bool gmailTrash = false)
    {
        if (!SupportsManagedOAuth(binding.Provider)) throw new InvalidOperationException(L.T("请选择 Gmail 或 Outlook / Microsoft 365。"));
        if (binding.Email.Length == 0) throw new InvalidOperationException(L.T("请输入邮箱地址。"));
        if (binding.ClientId.Length == 0) throw new InvalidOperationException(L.T("浏览器登录功能暂未配置，请稍后再试。"));
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "MailWorker.exe")) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.ArgumentList.Add("--oauth-login");
        start.ArgumentList.Add(binding.OAuthProvider);
        start.ArgumentList.Add(binding.Email);
        start.ArgumentList.Add(binding.ClientId);
        start.ArgumentList.Add("--tenant");
        start.ArgumentList.Add(binding.Tenant);
        start.ArgumentList.Add("--private-input");
        if (gmailTrash) start.ArgumentList.Add("--gmail-trash");
        using var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        try {
            if (!process.Start()) throw new InvalidOperationException(L.T("无法启动 OAuth 登录工具，请重新安装完整应用。"));
            using var registration = cancellationToken.Register(() => {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            var privateInput = JsonSerializer.Serialize(new {
                client_secret = binding.Provider == "gmail" ? OAuthApplicationCredentials.ClientSecret(binding.Provider) : "",
                mailbox_proxy = new {
                    proxy_mode = proxy.Mode, proxy_host = proxy.Host, proxy_port = proxy.Port
                }
            });
            await process.StandardInput.WriteAsync(privateInput.AsMemory(), cancellationToken);
            await process.StandardInput.FlushAsync(cancellationToken);
            process.StandardInput.Close();
            await process.WaitForExitAsync(cancellationToken);
            _ = await stderr;
            var output = await stdout;
            if (output.Length > 65536 && process.ExitCode == 0)
                throw new InvalidOperationException(L.T("OAuth 登录工具返回的数据过大。") + " [OAUTH_RESPONSE_TOO_LARGE]");
            using var document = JsonDocument.Parse(output);
            var response = document.RootElement;
            if (process.ExitCode != 0 || (response.ValueKind == JsonValueKind.Object && response.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False)) {
                var message = WorkerDiagnostics.Message(response, L.T("OAuth 登录失败。"));
                throw new InvalidOperationException(message + " " + WorkerDiagnostics.Exit(process));
            }
            if (!IsManagedOAuthBundle(response, binding))
                throw new InvalidOperationException(L.T("OAuth 登录返回的邮箱与所填地址不一致；没有保存凭据。") + " [OAUTH_BINDING_MISMATCH]");
            return response.GetRawText();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
        catch (JsonException error) {
            throw new InvalidOperationException(L.T("OAuth 登录工具返回了无法识别的结果。") +
                " " + WorkerDiagnostics.Exit(process) + " " + WorkerDiagnostics.NativeCode(error), error);
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception) {
            throw new InvalidOperationException(L.T("无法启动或读取 OAuth 登录工具，请重新安装完整应用。") +
                " " + WorkerDiagnostics.NativeCode(error), error);
        }
    }
    void CancelMainOAuthLogin()
    {
        if (mainOAuthSigningIn) mainOAuthCancellation?.Cancel();
    }
    void EnsureManagedOAuthBinding(string credential, OAuthMailboxBinding binding)
    {
        if (!IsManagedOAuthBundle(credential, binding))
            throw new InvalidOperationException(L.T("OAuth 登录返回的邮箱与所填地址不一致；没有保存凭据。") + " [OAUTH_BINDING_MISMATCH]");
    }
    static bool IsManagedOAuthBundle(JsonElement root, OAuthMailboxBinding binding) =>
        root.ValueKind == JsonValueKind.Object && SupportsManagedOAuth(binding.Provider) &&
        root.TryGetProperty("schema", out var schema) && schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out var version) && version == 1 &&
        JsonText(root, "provider") == binding.OAuthProvider &&
        string.Equals(JsonText(root, "email"), binding.Email, StringComparison.OrdinalIgnoreCase) &&
        JsonText(root, "client_id") == binding.ClientId &&
        (binding.Provider != "outlook" || OAuthTenantName(JsonText(root, "tenant")) == binding.Tenant) &&
        root.TryGetProperty("access_token", out var access) && access.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(access.GetString()) &&
        root.TryGetProperty("refresh_token", out var refresh) && refresh.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(refresh.GetString());
    static bool IsManagedOAuthBundle(string secret, OAuthMailboxBinding binding)
    {
        if (!secret.TrimStart().StartsWith("{", StringComparison.Ordinal)) return false;
        try {
            using var document = JsonDocument.Parse(secret);
            return IsManagedOAuthBundle(document.RootElement, binding);
        } catch (JsonException) { return false; }
    }
    async Task SignInMainMailbox()
    {
        if (!MainManagedOAuth)
            throw new InvalidOperationException(L.T("请先选择网页登录并自动续期。"));
        var draft = SelectedMailboxDraft ?? throw new InvalidOperationException(L.T("请先选择或添加邮箱。"));
        var binding = MainOAuthBinding();
        var proxy = mailProxy.OAuthSnapshot();
        var gmailTrash = oauthLoginButton.Tag is true;
        mainOAuthCancellation?.Dispose();
        mainOAuthCancellation = new CancellationTokenSource();
        var token = mainOAuthCancellation.Token;
        bool IsCurrent() => !exitRequested && MainManagedOAuth && ReferenceEquals(draft, SelectedMailboxDraft)
            && binding == MainOAuthBinding() && proxy == mailProxy.OAuthSnapshot();
        mainOAuthSigningIn = true; UpdateOAuthControls();
        try {
            var credential = await RunOAuthSignIn(binding, proxy, token, gmailTrash);
            if (!IsCurrent()) return;
            EnsureManagedOAuthBinding(credential, binding);
            managedMailCredential = credential;
            UpdateOAuthControls();
            RefreshSettingsDirty();
            Desktop.Message(WinRT.Interop.WindowNative.GetWindowHandle(this),
                L.T("授权完成；点击“保存邮箱设置”后生效。"));
        }
        catch (OperationCanceledException) when (!IsCurrent()) { }
        finally { mainOAuthSigningIn = false; UpdateOAuthControls(); }
    }
    static string OnlineGuide(string language, bool account = false)
    {
        var locale = language switch { "en" or "chinglish" => "en/", "es" => "es/", _ => "" };
        return "https://benson-yiyan.github.io/benson-mail-assistant/guide/" + locale + (account ? "#accounts" : "");
    }

    static bool TryOpenGuide(string address)
    {
        try { Open(address); return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    static Task OpenQuickStartGuide()
    {
        if (TryOpenGuide(OnlineGuide(L.Code))) return Task.CompletedTask;
        var path = L.GuidePath("quick_start");
        if (!File.Exists(path)) throw new FileNotFoundException(L.T("无法打开使用指南，请重新安装邮件小秘书。"));
        Open(path); return Task.CompletedTask;
    }
    static Task LaunchInstalledUninstaller()
    {
        var executable = Directory.EnumerateFiles(AppContext.BaseDirectory, "Uninstall-BensonMail-*.exe")
            .OrderByDescending(path => path).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(executable))
            throw new FileNotFoundException(L.Bootstrap(
                "无法打开卸载程序，请从开始菜单打开邮件小秘书文件夹。",
                "Could not open the uninstaller. Open the Email Assistant folder from the Start menu.",
                "No se pudo abrir el desinstalador. Abre la carpeta del Asistente de correo electrónico desde el menú Inicio."));
        Process.Start(new ProcessStartInfo(executable) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory });
        return Task.CompletedTask;
    }
    static string AccountGuidePath => L.GuidePath("mail_account");
    static Task OpenAccountGuide()
    {
        if (TryOpenGuide(OnlineGuide(L.Code, account: true))) return Task.CompletedTask;
        var path = AccountGuidePath;
        if (!File.Exists(path)) path = Path.Combine(AppContext.BaseDirectory, "Mail-account-setup-zh.txt");
        if (!File.Exists(path)) throw new FileNotFoundException(L.T("无法打开邮箱设置教程，请重新安装邮件小秘书。"));
        Open(path);
        return Task.CompletedTask;
    }
    StackPanel CredentialHelp(Func<string> provider)
    {
        var guide = Action(L.T("如何获取授权码？"), OpenAccountGuide);
        var site = Action(L.T("打开邮箱服务商网站"), () =>
        {
            var address = provider() switch
            {
                "163" => "https://mail.163.com/",
                "126" => "https://mail.126.com/",
                "yeah" => "https://www.yeah.net/",
                "qq" => "https://mail.qq.com/",
                "exmail" => "https://exmail.qq.com/",
                "icloud" => "https://account.apple.com/",
                "yahoo" => "https://login.yahoo.com/account/security",
                _ => "",
            };
            return address.Length == 0 ? OpenAccountGuide() : OpenCredentialPage(address);
        });
        return Row(guide, site);
    }
    static Task OpenCredentialPage(string address)
    {
        Open(address);
        return Task.CompletedTask;
    }
    static void Open(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    async Task ToggleService()
    {
        if (!toggle.IsEnabled) return;
        var stopping = running;
        toggle.IsEnabled = false;
        try
        {
            await Call(stopping ? "pause" : "start");
            if (!stopping) { running = true; status.Text = L.T("运行中"); RefreshServiceButtons(); }
        }
        finally { if (!exitRequested) toggle.IsEnabled = true; }
    }
    async Task Guard(Func<Task> work)
    {
        if (exitRequested) return;
        try { await work(); } catch (Exception e) { if (!exitRequested) PresentError(e.Message); }
    }
    async Task<JsonElement> Call(string name, object? data = null)
    {
        detail.Text = L.T("正在处理…");
        var result = await bridge.Call(name, data);
        if (!exitRequested && result.ValueKind == JsonValueKind.String) detail.Text = L.T(result.GetString());
        return result;
    }
    static string OptionalMailUsername(string address, string username) =>
        string.Equals(address.Trim(), username.Trim(), StringComparison.OrdinalIgnoreCase) ? "" : username;
    static void RefreshMailLogin(TextBox address, TextBox username, TextBlock summary)
    {
        var custom = username.Text.Trim();
        summary.Visibility = custom.Length > 0 && !string.Equals(custom, address.Text.Trim(), StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible : Visibility.Collapsed;
        summary.Text = L.T("当前使用自定义登录用户名：") + custom + "\n" +
            L.T("修改邮箱地址不会更改此登录名；请在“高级连接选项”中确认。");
    }
    static void BindMailLogin(TextBox address, TextBox username, TextBlock summary)
    {
        address.BeforeTextChanging += (_, _) => {
            // Read the actual old Text synchronously: TextChanged may be queued until after a save.
            if (string.Equals(username.Text.Trim(), address.Text.Trim(), StringComparison.OrdinalIgnoreCase)) username.Text = "";
        };
        address.TextChanged += (_, _) => RefreshMailLogin(address, username, summary);
        username.TextChanged += (_, _) => RefreshMailLogin(address, username, summary);
        RefreshMailLogin(address, username, summary);
    }
    // Per-mailbox proxy settings never change the mailbox's identity or progress.
    sealed record OAuthMailboxProxy(string Mode, string Host, int Port);
    sealed class MailProxyControls
    {
        internal readonly ComboBox Mode = new() { Header = L.T("收信代理"), HorizontalAlignment = HorizontalAlignment.Stretch };
        internal readonly TextBox Host = new() { Header = L.T("代理地址"), PlaceholderText = "127.0.0.1" };
        internal readonly TextBox Port = new() { Header = L.T("代理端口"), PlaceholderText = "10808" };
        internal readonly StackPanel Panel;
        internal Action? Changed;
        readonly StackPanel custom;
        static readonly string[] modes = { "direct", "system", "http", "socks5" };
        internal string Value => Mode.SelectedIndex >= 0 && Mode.SelectedIndex < modes.Length ? modes[Mode.SelectedIndex] : "direct";
        internal MailProxyControls()
        {
            foreach (var label in new[] { "直连（不使用代理）", "系统代理", "HTTP CONNECT 代理", "SOCKS5 代理" }) Mode.Items.Add(L.T(label));
            custom = Stack(Host, Port);
            Panel = Stack(Mode, custom, Note(L.T("仅用于此邮箱收信。使用 v2rayN 等工具时，请先启动代理，并确认地址和端口与代理软件一致。系统代理不可用时会报错，不会自动改为直连；暂不支持代理用户名和密码。")));
            foreach (var control in new Control[] { Mode, Host, Port }) control.FontFamily = MailTypography.Font;
            Mode.SelectionChanged += (_, _) => {
                var explicitProxy = Value is "http" or "socks5";
                custom.Visibility = explicitProxy ? Visibility.Visible : Visibility.Collapsed;
                if (explicitProxy && Host.Text.Trim().Length == 0) Host.Text = "127.0.0.1";
                if (explicitProxy && Port.Text.Trim().Length == 0) Port.Text = "10808";
                Changed?.Invoke();
            };
            Host.TextChanged += (_, _) => Changed?.Invoke();
            Port.TextChanged += (_, _) => Changed?.Invoke();
            Mode.SelectedIndex = 0;
        }
        internal int ValidPort()
        {
            if (Value is not ("http" or "socks5")) return int.TryParse(Port.Text, out var optional) ? optional : 10808;
            if (Host.Text.Trim().Length == 0) throw new InvalidOperationException(L.T("请输入代理地址。"));
            if (!int.TryParse(Port.Text, out var port) || port < 1 || port > 65535)
                throw new InvalidOperationException(L.T("请输入 1–65535 之间的代理端口。"));
            return port;
        }
        internal void Load(JsonElement config)
        {
            Host.Text = config.TryGetProperty("proxy_host", out var host) ? host.GetString() ?? "" : "";
            Port.Text = config.TryGetProperty("proxy_port", out var port) ? port.ToString() : "";
            var mode = config.TryGetProperty("proxy_mode", out var value) ? value.GetString() : "direct";
            Mode.SelectedIndex = Math.Max(0, Array.IndexOf(modes, mode));
        }
        internal void CopyFrom(MailProxyControls source)
        {
            Host.Text = source.Host.Text; Port.Text = source.Port.Text; Mode.SelectedIndex = source.Mode.SelectedIndex;
        }
        internal OAuthMailboxProxy OAuthSnapshot() => Value is "http" or "socks5"
            ? new(Value, Host.Text.Trim(), ValidPort()) : new(Value, "", 10808);
    }
    Task SaveMail() => SaveSettingsPage("mail");
    Task SaveAI() => SaveSettingsPage("ai");
    Task PickHarness() => PickLauncher(harnessPath);
    Task PickCodex() => PickLauncher(codexPath);
    async Task PickLauncher(TextBox field)
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".exe"); picker.FileTypeFilter.Add(".cmd");
        var picked = await picker.PickSingleFileAsync();
        if (picked != null && !exitRequested) field.Text = picked.Path;
    }
    async Task PickFolder()
    {
        var path = await PickFolderPath();
        if (path != null) folder.Text = path;
    }
    async Task<string?> PickFolderPath()
    {
        var picker = new Windows.Storage.Pickers.FolderPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        var picked = await picker.PickSingleFolderAsync();
        return exitRequested ? null : picked?.Path;
    }
    static Report ParseReport(JsonElement row)
    {
        var path = row.GetProperty("path").GetString()!;
        var report = new Report(path, row.GetProperty("title").GetString()!,
            row.GetProperty("sender").GetString()!, row.GetProperty("time").GetString()!,
            row.GetProperty("attachments").ValueKind == JsonValueKind.Null ? null : row.GetProperty("attachments").GetBoolean()) {
            account = row.TryGetProperty("account", out var reportAccount) ? reportAccount.GetString() ?? "" : "",
            day = row.TryGetProperty("day", out var reportDay) ? reportDay.GetString() ?? "" : "",
            sender_email = row.TryGetProperty("sender_email", out var reportSender) ? reportSender.GetString() ?? "" : "",
            original_available = row.TryGetProperty("original_available", out var originalAvailable) &&
                originalAvailable.ValueKind == JsonValueKind.True,
            is_multi_summary = IsMultiSummaryPath(path)
        };
        return report;
    }
    static bool IsMultiSummaryPath(string path)
    {
        var parts = Path.GetFullPath(path).Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 4 && parts[^4] == "全部邮箱" && parts[^3] == "多选总结" &&
               DateTime.TryParseExact(parts[^2], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                   DateTimeStyles.None, out _);
    }
    ListViewItem MultiSummaryItem(Report report)
    {
        var accountLabel = report.account.Length > 0 ? report.account : L.Bootstrap("未知邮箱", "Unknown mailbox", "Buzón desconocido");
        var details = string.Join(" · ", new[] { report.sender, accountLabel, report.time }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
        var content = Stack(
            new TextBlock { Text = report.title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap, MaxWidth = 560 },
            new TextBlock { Text = details, FontSize = 12, Opacity = .7,
                TextWrapping = TextWrapping.Wrap, MaxWidth = 560 });
        if (!report.original_available) content.Children.Add(new TextBlock {
            Text = L.Bootstrap("缺少原邮件数据，不能选择", "Original email data is missing; this item cannot be selected.",
                "Faltan los datos del correo original; no se puede seleccionar."),
            FontSize = 12, Foreground = new SolidColorBrush(Microsoft.UI.Colors.DarkOrange),
            TextWrapping = TextWrapping.Wrap, MaxWidth = 560
        });
        return new ListViewItem {
            Tag = report, Content = content, Padding = new Thickness(10),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsEnabled = report.original_available
        };
    }
    static bool IsValidMultiSummarySelection(int count) =>
        count >= MinimumMultiSummarySelection && count <= MaximumMultiSummarySelection;
    static bool CanSelectMultiSummaryItem(Report report, bool selected, int selectedCount) =>
        report.original_available && (selected || selectedCount < MaximumMultiSummarySelection);
    static void UpdateMultiSummaryItemStates(ListView list, IReadOnlyCollection<Report> selectedReports, int selectedCount)
    {
        var selectedPaths = new HashSet<string>(selectedReports.Select(report => report.path), StringComparer.OrdinalIgnoreCase);
        foreach (var row in list.Items.OfType<ListViewItem>())
            if (row.Tag is Report report)
                row.IsEnabled = CanSelectMultiSummaryItem(report, selectedPaths.Contains(report.path), selectedCount);
    }
    static string MultiSummarySelectionStatusText(int selectedCount) =>
        selectedCount >= MaximumMultiSummarySelection
            ? L.Bootstrap($"已选满 {MaximumMultiSummarySelection} 封；取消勾选后可继续选择。",
                $"Limit reached: {selectedCount} / {MaximumMultiSummarySelection}. Deselect an email to continue.",
                $"Límite alcanzado: {selectedCount} / {MaximumMultiSummarySelection}. Desmarca un correo para continuar.")
            : L.Bootstrap($"已选择 {selectedCount} / {MaximumMultiSummarySelection} 封",
                $"{selectedCount} / {MaximumMultiSummarySelection} selected",
                $"{selectedCount} / {MaximumMultiSummarySelection} seleccionados");
    async Task MultiSummary()
    {
        if (exitRequested) return;
        var result = await bridge.Call("reports", new {
            query = "", sender = "", start = "", end = "", attachments = "全部"
        });
        var candidates = result.EnumerateArray().Select(ParseReport)
            .Where(report => !report.is_multi_summary).ToList();
        if (candidates.Count == 0) {
            detail.Text = L.Bootstrap("没有可选择的已读取邮件报告。", "There are no read email reports to select.", "No hay informes de correo leídos para seleccionar.");
            return;
        }

        var list = new ListView {
            SelectionMode = ListViewSelectionMode.Multiple,
            MaxHeight = 460,
            MinWidth = 600,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var selectedInOrder = new List<Report>();
        var count = new TextBlock {
            Text = L.Bootstrap($"已选择 0 / {MaximumMultiSummarySelection} 封",
                $"0 / {MaximumMultiSummarySelection} selected",
                $"0 / {MaximumMultiSummarySelection} seleccionados"),
            Opacity = .7
        };
        foreach (var report in candidates) {
            list.Items.Add(MultiSummaryItem(report));
        }
        var dialog = new ContentDialog {
            XamlRoot = layout.XamlRoot,
            Title = L.Bootstrap("选择要多选总结的邮件", "Select emails to summarize", "Selecciona los correos para resumir"),
            Content = Stack(
                Note(L.Bootstrap("可跨已添加的邮箱选择。只会把所选邮件及其可读取的附件文字发送给当前 AI。",
                    "You can select emails from different added accounts. Only selected messages and readable attachment text are sent to the current AI.",
                    "Puedes seleccionar correos de distintas cuentas añadidas. Solo se enviarán a la IA actual los mensajes seleccionados y el texto legible de sus archivos adjuntos.")),
                Note(L.Bootstrap("至少选择 2 封邮件。", "Select at least two emails.", "Selecciona al menos dos correos.")),
                Note(L.Bootstrap("最多选择 100 封。达到上限后，取消勾选已选邮件即可继续选择。",
                    "Select up to 100 emails. At the limit, deselect an email to choose another.",
                    "Puedes seleccionar hasta 100 correos. Al llegar al límite, desmarca uno para elegir otro.")),
                count, list),
            PrimaryButtonText = L.Bootstrap("确认总结", "Summarize", "Confirmar resumen"),
            CloseButtonText = L.Bootstrap("取消", "Cancel", "Cancelar"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false
        };
        Report? ResolveReport(object? item)
        {
            if (item is Report report) return report;
            if (item is ListViewItem row && row.Tag is Report tagged) return tagged;
            return list.Items.OfType<ListViewItem>()
                .FirstOrDefault(row => ReferenceEquals(row, item) || ReferenceEquals(row.Content, item))?.Tag as Report;
        }
        var rejectingOverflowSelection = false;
        void UpdateSelectionPresentation()
        {
            var selectedCount = selectedInOrder.Count;
            UpdateMultiSummaryItemStates(list, selectedInOrder, selectedCount);
            count.Text = MultiSummarySelectionStatusText(selectedCount);
            dialog.IsPrimaryButtonEnabled = IsValidMultiSummarySelection(selectedCount);
        }
        list.SelectionChanged += (_, change) => {
            if (rejectingOverflowSelection) return;
            foreach (var item in change.RemovedItems) {
                var report = ResolveReport(item);
                if (report != null) selectedInOrder.RemoveAll(value => value.path == report.path);
            }
            var rejected = new List<object>();
            foreach (var item in change.AddedItems) {
                var report = ResolveReport(item);
                if (report == null || !report.original_available) {
                    rejected.Add(item);
                    continue;
                }
                if (selectedInOrder.Any(value => string.Equals(value.path, report.path, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (selectedInOrder.Count >= MaximumMultiSummarySelection) rejected.Add(item);
                else selectedInOrder.Add(report);
            }
            if (rejected.Count > 0) {
                rejectingOverflowSelection = true;
                try { foreach (var item in rejected) list.SelectedItems.Remove(item); }
                finally { rejectingOverflowSelection = false; }
            }
            UpdateSelectionPresentation();
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary ||
            !IsValidMultiSummarySelection(selectedInOrder.Count)) return;

        detail.Text = L.Bootstrap("正在总结所选邮件…", "Summarizing selected emails…", "Resumiendo los correos seleccionados…");
        var response = await Assistant("multi_summary", new {
            paths = selectedInOrder.Select(report => Path.GetFullPath(report.path)).ToArray()
        });
        var summaryPath = JsonText(response, "path");
        if (summaryPath.Length == 0) throw new InvalidOperationException(L.Bootstrap(
            "AI 已完成，但没有返回报告路径。", "AI finished but did not return a report path.", "La IA terminó, pero no devolvió la ruta del informe."));

        // Reveal the new report even if the user had narrowed the report page with search or filters.
        appliedReportQuery = search.Text = sender.Text = "";
        from.Date = to.Date = null;
        attachment.SelectedIndex = 0;
        await Refresh(summaryPath, revealTreeSelection: true);
        detail.Text = L.Bootstrap("多选总结已完成。", "Multi-email summary is complete.", "El resumen de varios correos está listo.");
    }
    Task ApplyReportSearch()
    {
        appliedReportQuery = search.Text.Trim();
        return Refresh();
    }

    async Task Refresh(string? selectedOverride = null, bool revealTreeSelection = false)
    {
        if (exitRequested) return;
        searchTimer.Stop();
        var generation = ++reportGeneration;
        var selected = selectedOverride ?? SelectedReport?.path;
        var result = await bridge.Call("reports", new { query = appliedReportQuery, sender = sender.Text,
            start = from.Date?.ToString("yyyy-MM-dd") ?? "", end = to.Date?.ToString("yyyy-MM-dd") ?? "",
            attachments = attachment.SelectedIndex == 1 ? "有附件" : attachment.SelectedIndex == 2 ? "无附件" : "全部" });
        if (exitRequested || generation != reportGeneration) return;
        reportRows.Clear();
        foreach (var row in result.EnumerateArray()) reportRows.Add(ParseReport(row));
        if (revealTreeSelection && selected != null && reportTree.IsChecked == true) {
            var selectedReport = reportRows.FirstOrDefault(report => string.Equals(report.path, selected, StringComparison.OrdinalIgnoreCase));
            if (selectedReport?.is_multi_summary == true) {
                reportTreePath.Clear();
                reportTreePath.AddRange(new[] { MultiSummaryTreeKey, selectedReport.day });
            }
        }
        RenderReportRows(selected);
        reportCount.Text = L.T($"{reportRows.Count} 封邮件");
    }
    static readonly string[] DefaultReportGrouping = { "mailbox", "date", "sender" };
    string[] reportGrouping = DefaultReportGrouping;
    string ReportAccount(Report report) => string.IsNullOrEmpty(report.account) ? "unknown-account" : report.account;
    string ReportSender(Report report) => "From " + (string.IsNullOrEmpty(report.sender_email) ? "unknown-sender" : report.sender_email);
    string ReportTreeLabel(int level, string name) =>
        name == MultiSummaryTreeKey ? L.Bootstrap("多选总结", "Multi-summary", "Resumen múltiple") :
        name == "unknown-account" ? L.T("未知邮箱") :
        name.StartsWith("From ", StringComparison.Ordinal)
            ? L.T("From ") + (name == "From unknown-sender" ? L.T("未知发件人") : name[5..]) : name;
    IReadOnlyList<string> ReportTreeSegments(Report report)
    {
        if (report.is_multi_summary) return new[] { MultiSummaryTreeKey, report.day };
        return reportGrouping.Select(level => level switch {
            "mailbox" => ReportAccount(report),
            "date" => report.day,
            _ => ReportSender(report)
        }).ToArray();
    }
    static bool IsReportDateFolder(string name) =>
        DateOnly.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    bool relabelingReportRows;
    void RenderReportRows(string? selected = null)
    {
        var tree = reportTree.IsChecked == true;
        var multiSummaryBranch = reportTreePath.Count > 0 && reportTreePath[0] == MultiSummaryTreeKey;
        var folderDepth = multiSummaryBranch ? 2 : reportGrouping.Length;
        var showingFolders = tree && reportTreePath.Count < folderDepth;
        batchReportChecks.Clear();
        untrashableBatchPaths.Clear();
        untrashableSelectedCount = 0;
        reports.Items.Clear();
        reportFolderRows.Children.Clear();
        reports.Visibility = showingFolders ? Visibility.Collapsed : Visibility.Visible;
        reportFolderScroll.Visibility = showingFolders ? Visibility.Visible : Visibility.Collapsed;
        reportFolderHeader.Visibility = reportPathScroll.Visibility = tree ? Visibility.Visible : Visibility.Collapsed;
        reportCurrentFolder.Text = reportTreePath.Count == 0 ? L.T("全部邮箱") : ReportTreeLabel(reportTreePath.Count - 1, reportTreePath[^1]);
        ToolTipService.SetToolTip(reportCurrentFolder, reportCurrentFolder.Text);
        reportTreeUp.IsEnabled = reportTreePath.Count > 0;
        reportBreadcrumb.Text = string.Join(" / ", new[] { L.T("全部邮箱") }.Concat(reportTreePath.Select((name, level) => ReportTreeLabel(level, name))));
        IEnumerable<Report> shown = reportRows;
        if (tree) {
            for (var level = 0; level < reportTreePath.Count; level++) {
                var depth = level;
                var component = reportTreePath[depth];
                shown = shown.Where(report => {
                    var segments = ReportTreeSegments(report);
                    return segments.Count > depth && segments[depth] == component;
                }).ToArray();
            }
            if (reportTreePath.Count < folderDepth) {
                // A repaired or stale breadcrumb can be deeper than some report
                // shapes (multi-summary reports have no sender level). Only group
                // rows that actually contain the next path component.
                shown = shown.Where(report => ReportTreeSegments(report).Count > reportTreePath.Count);
                Func<Report, string> key = report => ReportTreeSegments(report)[reportTreePath.Count];
                batchReportPaths.Clear();
                UpdateReportBatchToolbar();
                var grouped = shown.GroupBy(key).ToArray();
                var dateFolders = grouped.Length > 0 && grouped.All(group => IsReportDateFolder(group.Key));
                var ordered = dateFolders
                    ? grouped.OrderByDescending(group => group.Key, StringComparer.Ordinal)
                    : grouped.OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase);
                foreach (var group in ordered) {
                    var folder = group.Key;
                    var folderButton = new Button {
                        Content = Row(new SymbolIcon(Symbol.Folder) { Width = 20 },
                            new TextBlock { FontFamily = MailTypography.Font, Text = ReportTreeLabel(reportTreePath.Count, folder),
                                TextWrapping = TextWrapping.Wrap, MaxWidth = 200 },
                            new TextBlock { Text = group.Count().ToString(), Opacity = .6 }),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch
                    };
                    Secondary(folderButton);
                    folderButton.Click += async (_, _) => {
                        // Let the complete WinUI pointer/click transaction unwind before
                        // replacing the ListView's generated item containers.
                        await Task.Delay(80);
                        if (exitRequested || reportTree.IsChecked != true) return;
                        reportTreePath.Add(folder);
                        RenderReportRows();
                    };
                    folderButton.Tag = new ReportFolder(folder);
                    reportFolderRows.Children.Add(folderButton);
                }
                return;
            }
        }
        var visible = shown.ToArray();
        batchReportPaths.IntersectWith(visible.Select(report => report.path));
        foreach (var report in visible) {
            if (!CanTrashOriginal(report)) {
                untrashableBatchPaths.Add(report.path);
                if (batchReportPaths.Contains(report.path)) untrashableSelectedCount++;
            }
        }
        foreach (var report in visible) {
            var lines = Stack(new TextBlock { FontFamily = MailTypography.Font, Text = report.title, FontSize = 15,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { FontFamily = MailTypography.Font, Text = report.sender, FontSize = 12, Opacity = .7, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { FontFamily = MailTypography.Font, Text = report.time, FontSize = 12, Opacity = .55 });
            lines.Spacing = 6;
            var item = new ListViewItem { Tag = report, Content = lines,
                Padding = new Thickness(12), CornerRadius = new CornerRadius(4),
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            if (reportBatchMode) {
                var check = new CheckBox { Content = lines, IsChecked = batchReportPaths.Contains(report.path),
                    IsEnabled = !reportBatchBusy, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch, MinWidth = 0 };
                batchReportChecks[report.path] = check;
                check.Checked += (_, _) => {
                    if (changingBatchChecks) return;
                    if (batchReportPaths.Add(report.path) && untrashableBatchPaths.Contains(report.path)) untrashableSelectedCount++;
                    UpdateReportBatchToolbar();
                };
                check.Unchecked += (_, _) => {
                    if (changingBatchChecks) return;
                    if (batchReportPaths.Remove(report.path) && untrashableBatchPaths.Contains(report.path)) untrashableSelectedCount--;
                    UpdateReportBatchToolbar();
                };
                item.Content = check;
            }
            item.ContextFlyout = ReportActionsMenu(report);
            reports.Items.Add(item);
            if (report.path == selected) reports.SelectedItem = item;
        }
        UpdateReportBatchToolbar();
    }
    string ExportMailLabel => AT("导出邮件", "Export email", "Exportar correo");
    string DeleteReportLabel => AT("删除报告", "Delete report", "Eliminar informe");
    string TrashOriginalLabel => AT("移到邮箱垃圾箱", "Move to mailbox Trash", "Mover a la papelera del buzón");
    static bool CanTrashOriginal(Report report) => report.original_available && !report.is_multi_summary;

    void UpdateReportBatchToolbar()
    {
        multiSummaryButton.Visibility = reportBatchMode ? Visibility.Collapsed : Visibility.Visible;
        selectAllReports.Visibility = reportBatchButton.Visibility = finishReportBatch.Visibility = reportBatchMode ? Visibility.Visible : Visibility.Collapsed;
        reportBatchButton.IsEnabled = batchReportPaths.Count > 0 && !reportBatchBusy;
        finishReportBatch.IsEnabled = !reportBatchBusy;
        selectAllReports.IsEnabled = !reportBatchBusy && batchReportChecks.Count > 0;
        selectAllReports.Content = batchReportChecks.Count > 0 && batchReportPaths.Count == batchReportChecks.Count
            ? AT("取消全选", "Deselect all", "Deseleccionar todo") : AT("全选", "Select all", "Seleccionar todo");
        batchTrashOriginal.IsEnabled = batchReportPaths.Count > 0 &&
            untrashableSelectedCount == 0;
    }

    async Task ExecuteReportBatch(bool original)
    {
        if (reportBatchBusy) return;
        var selected = reportRows.Where(report => batchReportPaths.Contains(report.path)).ToArray();
        if (selected.Length == 0 || (original && selected.Any(report => !CanTrashOriginal(report)))) return;
        reportBatchBusy = true;
        UpdateReportBatchToolbar();
        try {
            var label = original ? TrashOriginalLabel : DeleteReportLabel;
            var count = selected.Length;
            var prompt = original
                ? AT($"将所选的 {count} 封邮件原件移到邮箱垃圾箱？", $"Move {count} selected original emails to mailbox Trash?", $"¿Mover {count} mensajes originales a la papelera del buzón?")
                : AT($"将所选的 {count} 份报告移到回收站？", $"Move {count} selected reports to the Recycle Bin?", $"¿Mover {count} informes a la papelera de reciclaje?");
            if (!await AgentConfirm(label, prompt)) return;
            var result = await bridge.Call("assistant_features", new {
                action = "batch_report_action",
                operation = original ? "trash_report_original" : "delete_report",
                paths = selected.Select(report => report.path).ToArray()
            });
            var completed = AgentItems(result, "completed").Select(item => item.GetString() ?? "").ToArray();
            batchReportPaths.ExceptWith(completed);
            reportBatchBusy = false;
            if (!original && completed.Length > 0) await Refresh();
            else RenderReportRows(SelectedReport?.path);
            var failures = AgentItems(result, "failures").Select(item => {
                var name = selected.FirstOrDefault(report => string.Equals(report.path, JsonText(item, "path"), StringComparison.OrdinalIgnoreCase))?.title;
                return name + " · " + JsonText(item, "error");
            });
            detail.Text = AT($"已完成 {completed.Length} 项", $"{completed.Length} completed", $"{completed.Length} completados")
                + "\n" + string.Join("\n", failures);
        } finally {
            reportBatchBusy = false;
            UpdateReportBatchToolbar();
        }
    }

    MenuFlyout ReportActionsMenu(Report report)
    {
        var menu = new MenuFlyout();
        var selectMultiple = new MenuFlyoutItem {
            Text = AT("多选", "Select multiple", "Selección múltiple"), IsEnabled = !reportBatchBusy
        };
        selectMultiple.Click += (_, _) => {
            DispatcherQueue.TryEnqueue(() => {
                if (exitRequested || reportBatchBusy) return;
                reportBatchMode = true;
                batchReportPaths.Add(report.path);
                RenderReportRows(SelectedReport?.path);
            });
        };
        menu.Items.Add(selectMultiple);
        if (reportBatchMode) return menu;
        menu.Items.Add(new MenuFlyoutSeparator());
        var export = new MenuFlyoutItem { Text = ExportMailLabel, IsEnabled = !report.is_multi_summary };
        export.Click += async (_, _) => await Guard(() => ExportMail(report));
        menu.Items.Add(export);
        void Add(string label, string prompt, string action, bool enabled)
        {
            var item = new MenuFlyoutItem { Text = label, IsEnabled = enabled };
            item.Click += async (_, _) => await Guard(async () => {
                if (!await AgentConfirm(prompt, report.title)) return;
                await bridge.Call("assistant_features", new { action, path = report.path });
                if (action == "delete_report") await Refresh();
                detail.Text = AT("操作已完成", "Action completed", "Acción completada") + " · " + label;
            });
            menu.Items.Add(item);
        }
        Add(AT("删除报告", "Delete report", "Eliminar informe"),
            AT("将本地报告移到回收站？", "Move the local report to the Recycle Bin?", "¿Mover el informe local a la papelera de reciclaje?"),
            "delete_report", true);
        Add(AT("移到邮箱垃圾箱", "Move to mailbox Trash", "Mover a la papelera del buzón"),
            AT("将邮件原件移到邮箱垃圾箱？", "Move the original email to mailbox Trash?", "¿Mover el correo original a la papelera del buzón?"),
            "trash_report_original", !IsMultiSummaryPath(report.path));
        return menu;
    }

    void RenderMigrationWarning()
    {
        migrationWarning.Visibility = migrationProblems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        migrationWarning.Text = L.T("部分旧报告未能整理到新目录；原文件已保留，其他功能可继续使用。")
            + "\n" + string.Join("\n", migrationProblems.Take(3).Select(problem =>
                Path.GetFileName(problem.source) + " · " + problem.error));
    }
    void HandleEvent(JsonElement ev)
    {
        if (ev.TryGetProperty("agent_chat_partial", out _)) { ReceiveAgentChatPartial(ev); return; }
        if (ev.TryGetProperty("chat_partial", out _)) { ReceiveChatPartial(ev); return; }
        var failure = ev.TryGetProperty("status", out var failureState) && failureState.GetString() is "需要检查" or "后台已停止";
        var errorScope = ev.TryGetProperty("mailbox_id", out var mailboxId) ? mailboxId.GetString() ?? "worker" : "worker";
        if (failure && ev.TryGetProperty("detail", out var failureDetail)) PresentError(failureDetail.GetString() ?? "", errorScope);
        else if (ev.TryGetProperty("check_done", out _) && failureState.ValueKind == JsonValueKind.String && failureState.GetString() == "运行中") ClearRecurringErrors(errorScope);
        if (ev.TryGetProperty("status", out var state))
        {
            var rawStatus = state.GetString();
            status.Text = L.T(rawStatus);
            if (rawStatus == "已暂停") { running = false; RefreshServiceButtons(); check.IsEnabled = true; }
            else if (rawStatus is "正在检查" or "正在分析") check.IsEnabled = false;
            else if (rawStatus == "需要检查") check.IsEnabled = true;
        }
        if (ev.TryGetProperty("detail", out var text)) {
            var raw = text.GetString() ?? "";
            var analyzing = ev.TryGetProperty("status", out var current) && current.GetString() == "正在分析";
            detailIsUserSubject = analyzing;
            if (failure) { detailIsUserSubject = false; detail.Text = ""; }
            else if (analyzing) detail.Text = raw;
            else { var separator = raw.IndexOf(" · ", StringComparison.Ordinal);
                detail.Text = separator < 0 ? L.T(raw) : raw[..(separator + 3)] + L.T(raw[(separator + 3)..]); }
        }
        if (ev.TryGetProperty("check_done", out _)) { check.IsEnabled = true; lastCheckAt = DateTime.Now; }
        if ((ev.TryGetProperty("policy_changed", out _) || ev.TryGetProperty("check_done", out _)) &&
            senderPolicyLoaded && !senderPolicyBusy && mailPage.Visibility == Visibility.Visible)
            _ = Guard(async () => {
                senderPolicySnapshot = (await bridge.Call("policy_status")).Clone();
                if (!exitRequested) RenderSenderPolicyRecords();
            });
        if (ev.TryGetProperty("report", out _)) _ = Guard(async () => await Refresh());
        if (NativeNotificationsAllowed() && ev.TryGetProperty("notification", out var notice) && notified.Add(notice.GetProperty("id").GetString()!))
        {
            try
            {
                var title = L.T(notice.GetProperty("title").GetString() ?? "邮件小秘书");
                var message = L.T(notice.GetProperty("message").GetString() ?? "收到新邮件");
                tray.ShowBalloonTip(5000, title[..Math.Min(title.Length, 63)],
                    message[..Math.Min(message.Length, 240)]);
            }
            catch { detail.Text = L.T("邮件报告照常保存；系统通知暂不可用，请查看报告列表。"); }
        }
    }
    async Task Initialize()
    {
        Program.Trace("Layout loaded");
        if (initialized) return;
        try
        {
            Program.Trace("Requesting startup configuration");
            var config = await bridge.Call("config");
            Program.Trace("Startup configuration received");
            if (config.TryGetProperty("report_migration", out var migration) &&
                migration.TryGetProperty("errors", out var migrationErrors) && migrationErrors.ValueKind == JsonValueKind.Array) {
                foreach (var problem in migrationErrors.EnumerateArray())
                    migrationProblems.Add((JsonText(problem, "source"), JsonText(problem, "error")));
            }
            if (await EnsureLanguage(L.Code)) {
                L.Select(L.Code); L.Apply(Content as UIElement, reports, savedMailboxes, detail, chatMessages, questionFiles, conversationStatus, senderPolicyAddresses, senderPolicyRecords, senderPolicyStatus);
                Title = L.T("邮件小秘书"); tray.Text = Title;
                await bridge.Call("save_language", new { ui_language = L.Code });
            }
            var presets = await bridge.Call("mail_presets");
            if (exitRequested) return;
            foreach (var preset in presets.EnumerateArray())
            {
                mailPresets.Add(preset.Clone());
                mailProvider.Items.Add(L.T(preset.GetProperty("name").GetString()));
            }
            SelectWorkspacePage(0);
            string Text(string key) => config.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
            harnessPath.Text = Text("harness_path"); account.Text = Text("account"); folder.Text = Text("output_dir"); apiBase.Text = Text("api_base"); model.Text = Text("api_model");
            var presetId = Text("mail_provider");
            mailProvider.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() ==
                (presetId.Length == 0 ? (Text("host").Length == 0 || Text("host") == "imap.163.com" ? "163" : "custom") : presetId));
            mailHost.Text = Text("host").Length == 0 ? "imap.163.com" : Text("host");
            mailPort.Text = config.TryGetProperty("port", out var savedPort) ? savedPort.ToString() : "993";
            mailUsername.Text = OptionalMailUsername(Text("account"), Text("username"));
            RefreshMailLogin(account, mailUsername, mailLoginSummary);
            mailFolder.Text = Text("mail_folder").Length == 0 ? "INBOX" : Text("mail_folder");
            mailSecurity.SelectedIndex = Text("security") == "starttls" ? 1 : 0;
            mailAuth.SelectedIndex = Text("mail_auth") == "oauth2" ? 1 : 0;
            mailProxy.Load(config);
            provider.SelectedIndex = Text("ai_provider") == "codex" ? 1 : Text("ai_provider") == "deepseek_harness" ? 2 : 0;
            interval.Text = config.GetProperty("interval").ToString();
            startup.IsOn = config.TryGetProperty("autostart", out var auto) && auto.GetBoolean();
            await ReloadMailboxes();
            await LoadSenderPolicy();
            LoadNotificationPreferences(config);
            await LoadPageDraft("mail"); await LoadPageDraft("ai"); await LoadPageDraft("general");
            var viewPreferences = await bridge.Call("report_view");
            SetReportGrouping(viewPreferences);
            reportTree.IsChecked = viewPreferences.GetProperty("report_tree").GetBoolean();
            initialized = true;
            detail.Text = L.T("无新邮件不调用 AI。关闭窗口后会继续在托盘运行。");
            RenderMigrationWarning();
            await Refresh();
            if (testResult != null) { await SelfTest(); return; }
            if (!config.GetProperty("has_mail_secret").GetBoolean() || account.Text.Length == 0)
                await Onboard();
            else if (config.TryGetProperty("enabled", out var enabled) && enabled.GetBoolean())
            {
                await Call("start"); running = true; RefreshServiceButtons(); status.Text = L.T("运行中");
            }
            updateStatus.Text = UpdateInstall.PreviousOutcome();
            updateTimer.Start();
            _ = CheckUpdates(false);
            if (Array.IndexOf(Program.Args, "--background") >= 0) AppWindow.Hide();
        }
        catch (Exception e)
        {
            PresentError(e.Message);
            if (testResult != null) { File.WriteAllText(testResult, JsonSerializer.Serialize(new { ok = false, error = e.ToString() })); await Exit(); }
        }
    }
    async Task Onboard(bool testing = false, bool addingMailbox = false)
    {
        if (!testing && !addingMailbox && !HasAcceptedLegalDocuments())
        {
            var accepted = new CheckBox { Content = L.T("我已阅读并同意隐私政策和服务条款。"), FontFamily = MailTypography.Font };
            var policy = new HyperlinkButton { Content = L.T("阅读隐私政策"), NavigateUri = new Uri("https://benson-yiyan.github.io/benson-mail-assistant/privacy.html"), FontFamily = MailTypography.Font };
            var terms = new HyperlinkButton { Content = L.T("阅读服务条款"), NavigateUri = new Uri("https://benson-yiyan.github.io/benson-mail-assistant/terms.html"), FontFamily = MailTypography.Font };
            var notice = Note(L.T("请先阅读隐私政策和服务条款。使用 AI 功能时，相关邮件内容会发送给你配置的 AI 服务；邮箱授权和 AI 数据使用由你分别控制。"));
            var legal = new ContentDialog { FontFamily = MailTypography.Font, XamlRoot = layout.XamlRoot,
                Title = L.T("开始前请阅读"), Content = Stack(notice, policy, terms, accepted),
                PrimaryButtonText = L.T("同意并继续配置"), CloseButtonText = L.T("退出"), DefaultButton = ContentDialogButton.Primary };
            legal.PrimaryButtonClick += (_, e) => { if (accepted.IsChecked != true) e.Cancel = true; };
            var consentResult = await legal.ShowAsync();
            if (consentResult != ContentDialogResult.Primary) { exiting = true; exitRequested = true; lifetime.Dispose(); tray.Visible = false; tray.Dispose(); bridge.Dispose(); Application.Current.Exit(); return; }
            try { SaveLegalDocumentAcceptance(); }
            catch (Exception consentError) { throw new InvalidOperationException(L.T("无法保存同意记录：") + L.T(consentError.Message)); }
        }
        var address = new TextBox { FontFamily = MailTypography.Font, Header = L.T("邮箱地址"), Text = account.Text };
        var secret = new PasswordBox { FontFamily = MailTypography.Font, Header = L.T("应用专用密码/授权码（不是登录密码）") };
        var presetChoice = new ComboBox { Header = L.T("邮箱服务商"), HorizontalAlignment = HorizontalAlignment.Stretch };
        var firstRunPermissionNote = Note(L.T("Gmail 浏览器登录使用 Gmail API 只读读取邮件，并在你确认后通过 Gmail API 发信；Outlook 浏览器登录使用 IMAP 收信和 SMTP 发信。"));
        var firstRunConfigurationNotice = Note(L.T("浏览器登录功能暂未配置，请稍后再试。"));
        var firstRunProxy = new MailProxyControls(); firstRunProxy.CopyFrom(mailProxy);
        var firstRunUsesBrowserLogin = true;
        var firstRunManagedCredential = "";
        var firstRunOAuthSigningIn = false;
        var firstRunDialogOpen = true;
        CancellationTokenSource? firstRunOAuthCancellation = null;
        Button firstRunOAuthLogin = null!;
        void CancelFirstRunOAuthLogin()
        {
            if (firstRunOAuthSigningIn) firstRunOAuthCancellation?.Cancel();
        }
        firstRunProxy.Changed = CancelFirstRunOAuthLogin;
        var firstRunOAuthModeChoice = new ComboBox {
            Header = L.T("登录方式"), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        firstRunOAuthModeChoice.Items.Add(L.T("浏览器登录"));
        firstRunOAuthModeChoice.Items.Add(L.T("手动访问令牌"));
        firstRunOAuthModeChoice.SelectedIndex = 0;
        firstRunOAuthModeChoice.SelectionChanged += (_, _) => {
            CancelFirstRunOAuthLogin();
            secret.Password = "";
            UpdateFirstRunOAuth();
        };
        var firstRunProviderExplicit = false;
        var firstRunSettingProvider = false;
        var host = new TextBox { Header = L.T("IMAP 收件服务器"), Text = mailHost.Text };
        var port = new TextBox { Header = L.T("端口"), Text = mailPort.Text };
        var username = new TextBox { Header = L.T("登录用户名（可选）"), PlaceholderText = L.T("留空使用邮箱地址"), Text = OptionalMailUsername(address.Text, mailUsername.Text) };
        var loginSummary = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        BindMailLogin(address, username, loginSummary);
        var mailboxFolder = new TextBox { Header = L.T("邮件文件夹"), Text = mailFolder.Text };
        var encryption = new ComboBox { Header = L.T("连接加密"), HorizontalAlignment = HorizontalAlignment.Stretch };
        encryption.Items.Add("SSL/TLS"); encryption.Items.Add("STARTTLS"); encryption.SelectedIndex = mailSecurity.SelectedIndex;
        foreach (var preset in mailPresets) presetChoice.Items.Add(L.T(preset.GetProperty("name").GetString()));
        presetChoice.SelectedIndex = mailProvider.SelectedIndex;
        string FirstRunProviderId() => presetChoice.SelectedIndex >= 0 && presetChoice.SelectedIndex < mailPresets.Count
            ? JsonText(mailPresets[presetChoice.SelectedIndex], "id") : "custom";
        void UpdateFirstRunOAuth()
        {
            var providerId = FirstRunProviderId();
            var managed = SupportsManagedOAuth(providerId);
            firstRunUsesBrowserLogin = managed && firstRunOAuthModeChoice.SelectedIndex == 0;
            var binding = OAuthBinding(providerId, address.Text, OAuthApplicationCredentials.ClientId(providerId), "common");
            if (!managed || !IsManagedOAuthBundle(firstRunManagedCredential, binding)) firstRunManagedCredential = "";
            firstRunOAuthModeChoice.Visibility = managed ? Visibility.Visible : Visibility.Collapsed;
            secret.Header = managed && !firstRunUsesBrowserLogin ? L.T("OAuth2 访问令牌") : L.T("应用专用密码/授权码（不是登录密码）");
            secret.Visibility = managed && firstRunUsesBrowserLogin ? Visibility.Collapsed : Visibility.Visible;
            firstRunPermissionNote.Visibility = managed && firstRunUsesBrowserLogin ? Visibility.Visible : Visibility.Collapsed;
            firstRunConfigurationNotice.Visibility = firstRunUsesBrowserLogin && string.IsNullOrWhiteSpace(binding.ClientId)
                ? Visibility.Visible : Visibility.Collapsed;
            if (firstRunOAuthLogin is not null) {
                firstRunOAuthLogin.Visibility = firstRunUsesBrowserLogin ? Visibility.Visible : Visibility.Collapsed;
                firstRunOAuthLogin.Content = firstRunManagedCredential.Length > 0 ? L.T("已授权") :
                    firstRunOAuthSigningIn ? L.T("等待浏览器授权…")
                    : providerId == "gmail" ? L.T("使用 Google 登录") : L.T("使用 Microsoft 登录");
                firstRunOAuthLogin.IsEnabled = firstRunUsesBrowserLogin && !string.IsNullOrWhiteSpace(binding.ClientId)
                    && address.Text.Contains('@') && !firstRunOAuthSigningIn && firstRunManagedCredential.Length == 0;
            }
        }
        void InferFirstRunProvider()
        {
            if (firstRunProviderExplicit || mailPresets.Count == 0) return;
            var inferred = DetectOAuthMailboxProvider(address.Text);
            if (inferred.Length == 0 && !SupportsManagedOAuth(FirstRunProviderId())) return;
            if (inferred.Length == 0) inferred = "custom";
            var index = mailPresets.FindIndex(p => JsonText(p, "id") == inferred);
            if (index < 0 || presetChoice.SelectedIndex == index) return;
            firstRunSettingProvider = true;
            try { presetChoice.SelectedIndex = index; }
            finally { firstRunSettingProvider = false; }
            UpdateFirstRunOAuth();
        }
        address.TextChanged += (_, _) => {
            CancelFirstRunOAuthLogin();
            if (!firstRunSettingProvider) InferFirstRunProvider();
            UpdateFirstRunOAuth();
        };
        presetChoice.SelectionChanged += (_, _) =>
        {
            CancelFirstRunOAuthLogin();
            if (presetChoice.SelectedIndex < 0) return;
            if (!firstRunSettingProvider) firstRunProviderExplicit = true;
            var preset = mailPresets[presetChoice.SelectedIndex];
            var id = JsonText(preset, "id");
            firstRunManagedCredential = ""; secret.Password = "";
            if (id == "custom") { host.Text = ""; firstRunOAuthModeChoice.SelectedIndex = 0; UpdateFirstRunOAuth(); return; }
            host.Text = preset.GetProperty("host").GetString(); port.Text = "993"; encryption.SelectedIndex = 0;
            firstRunOAuthModeChoice.SelectedIndex = 0;
            UpdateFirstRunOAuth();
        };
        var error = Note(""); error.IsTextSelectionEnabled = true;
        firstRunOAuthLogin = OAuthLoginButton(async () =>
        {
            var providerId = FirstRunProviderId();
            var binding = OAuthBinding(providerId, address.Text, OAuthApplicationCredentials.ClientId(providerId), "common");
            var proxy = firstRunProxy.OAuthSnapshot();
            bool IsCurrent() => firstRunDialogOpen && SupportsManagedOAuth(FirstRunProviderId()) &&
                binding == OAuthBinding(FirstRunProviderId(), address.Text, OAuthApplicationCredentials.ClientId(FirstRunProviderId()), "common") &&
                proxy == firstRunProxy.OAuthSnapshot() &&
                firstRunOAuthModeChoice.SelectedIndex == 0;
            firstRunOAuthCancellation?.Dispose();
            firstRunOAuthCancellation = new CancellationTokenSource();
            var token = firstRunOAuthCancellation.Token;
            firstRunOAuthSigningIn = true; UpdateFirstRunOAuth();
            try {
                var credential = await RunOAuthSignIn(binding, proxy, token);
                if (!IsCurrent()) return;
                EnsureManagedOAuthBinding(credential, binding);
                firstRunManagedCredential = credential;
                firstRunUsesBrowserLogin = true;
                UpdateFirstRunOAuth();
                Desktop.Message(WinRT.Interop.WindowNative.GetWindowHandle(this),
                    L.T("授权完成；点击“保存邮箱”后生效。"));
            }
            catch (OperationCanceledException) when (!IsCurrent()) { }
            finally {
                firstRunOAuthSigningIn = false;
                firstRunOAuthCancellation?.Dispose(); firstRunOAuthCancellation = null;
                UpdateFirstRunOAuth();
            }
        });
        UpdateFirstRunOAuth();
        var advanced = Stack(Row(port, encryption), username, loginSummary, mailboxFolder, firstRunProxy.Panel); advanced.Visibility = Visibility.Collapsed;
        var mailboxFields = Stack(presetChoice, address, host, firstRunOAuthModeChoice, secret,
            CredentialHelp(FirstRunProviderId), firstRunPermissionNote, firstRunOAuthLogin,
            Action(L.T("高级连接与代理选项"), () => { advanced.Visibility = advanced.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; return Task.CompletedTask; }),
            advanced, firstRunConfigurationNotice,
            Note(L.T("Gmail 浏览器登录无需开启 IMAP；Outlook／Microsoft 365 浏览器登录需要开启 IMAP。其他邮箱按服务商要求使用密码或客户端授权码。")));
        var onboardingAI = addingMailbox ? null : new OnboardingAI(this);
        var reportPath = new TextBlock { Text = folder.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var onboardingBusy = false;
        async Task RunOnboardingAction(Func<Task> action)
        {
            if (onboardingBusy) return;
            onboardingBusy = true;
            error.Text = "";
            try { await action(); }
            catch (Exception ex) { error.Text = L.T(ex.Message); PresentError(ex.Message); }
            finally { onboardingBusy = false; }
        }
        async Task SaveOnboardingAI()
        {
            if (onboardingAI == null) return;
            await bridge.Call("save_settings_page", new { page = "ai", values = onboardingAI.Values() });
            onboardingAI.Key.Password = "";
            await LoadPageDraft("ai");
            error.Text = L.T("本页设置已保存。");
        }
        UIElement dialogFields = mailboxFields;
        if (onboardingAI != null)
        {
            var saveMailbox = Action(L.T("保存邮箱"), () => RunOnboardingAction(async () => {
                await SaveOnboarding();
                error.Text = L.T("本页设置已保存。");
            }));
            var saveAI = Action(L.T("保存 AI 设置"), () => RunOnboardingAction(SaveOnboardingAI));
            var testAI = Action(L.T("测试 AI 连接"), () => RunOnboardingAction(async () => {
                await SaveOnboardingAI();
                var result = await bridge.Call("test_ai");
                error.Text = L.T(result.GetString());
            }));
            var browse = Action(L.T("浏览……"), async () => {
                var path = await PickFolderPath();
                if (path != null) reportPath.Text = path;
            });
            dialogFields = Stack(
                Note(L.T("连接邮箱、选好 AI，即可自动整理新来信。无需安装 Python 或其他开发工具。")),
                Card(Stack(Heading(L.T("1 · 连接邮箱")), mailboxFields, saveMailbox), 12),
                Card(Stack(Heading(L.T("2 · 选择 AI")), onboardingAI.Panel, Row(saveAI, testAI)), 12),
                Card(Stack(Heading(L.T("3 · 报告保存位置")), reportPath, browse), 12),
                Note(L.T("首次检查只记录现有邮件，之后的新来信才会生成报告。没有新邮件时不调用 AI。")));
        }
        var setupScroll = Scroll(dialogFields);
        setupScroll.MaxHeight = addingMailbox ? 400 : 475;
        var dialog = new ContentDialog { FontFamily = MailTypography.Font, XamlRoot = layout.XamlRoot,
            Title = L.T(addingMailbox ? "添加邮箱" : "欢迎使用邮件小秘书"),
            PrimaryButtonText = L.T(addingMailbox ? "保存邮箱" : "完成配置并开始监听"),
            CloseButtonText = L.T(addingMailbox ? "取消" : "稍后配置"), Content = Stack(setupScroll, error) };
        dialog.Closed += (_, _) => {
            firstRunDialogOpen = false;
            firstRunOAuthCancellation?.Cancel();
            if (onboardingAI != null) onboardingAI.Key.Password = "";
        };
        async Task SaveOnboarding()
        {
            if (!System.Net.Mail.MailAddress.TryCreate(address.Text.Trim(), out var parsedAddress) ||
                parsedAddress.Address != address.Text.Trim())
                throw new InvalidOperationException(L.T("请输入邮箱地址。"));
            if (string.IsNullOrWhiteSpace(host.Text) || !int.TryParse(port.Text, out var parsedPort) ||
                parsedPort < 1 || parsedPort > 65535)
                throw new InvalidOperationException(L.T("请输入有效的 IMAP 端口。"));
            if (firstRunUsesBrowserLogin ? firstRunManagedCredential.Length == 0 : secret.Password.Length == 0)
                throw new InvalidOperationException(L.T("请填写密码、客户端授权码或 OAuth2 访问令牌。"));
            if (addingMailbox || mailboxDraftIndex < 0) await CreateMailboxDraft();
            loadingMailboxes = true;
            try {
                mailProvider.SelectedIndex = presetChoice.SelectedIndex;
                account.Text = address.Text;
                mailAuth.SelectedIndex = SupportsManagedOAuth(FirstRunProviderId()) ? 1 : 0;
                oauthModeChoice.SelectedIndex = firstRunUsesBrowserLogin ? 0 : 1;
                mailSecret.Password = firstRunUsesBrowserLogin ? "" : secret.Password;
                managedMailCredential = firstRunUsesBrowserLogin ? firstRunManagedCredential : "";
                providerExplicitlySelected = firstRunProviderExplicit;
                mailHost.Text = host.Text; mailPort.Text = port.Text; mailUsername.Text = username.Text;
                mailFolder.Text = mailboxFolder.Text; mailSecurity.SelectedIndex = encryption.SelectedIndex;
                mailProxy.CopyFrom(firstRunProxy);
            }
            finally { loadingMailboxes = false; }
            UpdateOAuthControls();
            if (addingMailbox) {
                StoreMailboxDraft();
                RenderMailboxDraftNames();
                RefreshSettingsDirty();
            } else await SaveMail();
            RefreshMailLogin(address, username, loginSummary);
        }
        dialog.PrimaryButtonClick += async (_, e) =>
        {
            if (onboardingBusy || firstRunOAuthSigningIn) { e.Cancel = true; return; }
            var deferral = e.GetDeferral();
            onboardingBusy = true;
            try {
                if (onboardingAI != null) {
                    await bridge.Call("validate_settings_page", new { page = "ai", values = onboardingAI.Values() });
                    await bridge.Call("validate_settings_page", new { page = "general", values = new { output_dir = reportPath.Text } });
                }
                await SaveOnboarding();
                if (onboardingAI != null) {
                    await SaveOnboardingAI();
                    await bridge.Call("save_settings_page", new { page = "general", values = new { output_dir = reportPath.Text } });
                    folder.Text = reportPath.Text;
                    AcceptSettingsBaseline("general");
                    if (!running) await ToggleService();
                }
            }
            catch (Exception ex) { e.Cancel = true; error.Text = L.T(ex.Message); PresentError(ex.Message); }
            finally { onboardingBusy = false; deferral.Complete(); }
        };
        var showing = dialog.ShowAsync();
        if (testing)
        {
            await Task.Delay(400);
            if (!dialog.IsLoaded) throw new InvalidOperationException("First-run account dialog did not render");
            if (onboardingAI == null || !onboardingAI.Panel.IsLoaded || !onboardingAI.Key.IsLoaded)
                throw new InvalidOperationException("First-run AI configuration did not render");
            onboardingAI.UseFixtureAPI("https://onboarding.example.invalid/v1", "fixture-ai-model", "synthetic-onboarding-api-key");
            await SaveOnboardingAI();
            var savedAI = await bridge.Call("config");
            if (JsonText(savedAI, "ai_provider") != "api" || JsonText(savedAI, "api_base") != "https://onboarding.example.invalid/v1" ||
                JsonText(savedAI, "api_model") != "fixture-ai-model" || onboardingAI.Key.Password.Length != 0 ||
                savedAI.TryGetProperty("key", out _))
                throw new InvalidOperationException("First-run AI save did not persist endpoint and model or clear the API key field");
            Program.Trace("Passed: First-run AI settings use the normal settings save and clear the API key field");
            presetChoice.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() == "custom");
            host.Text = "imap.first-run.example.invalid"; port.Text = "1993";
            if (presetChoice.SelectedIndex < 0 || !host.IsLoaded || !port.IsLoaded ||
                host.Text != "imap.first-run.example.invalid")
                throw new InvalidOperationException("First-run custom mailbox configuration unavailable");
            address.Text = "onboard-old@example.invalid"; username.Text = address.Text;
            address.Text = "onboard-new@example.invalid";
            if (username.Text.Length != 0) throw new InvalidOperationException("First-run address edit retained an old default login");
            advanced.Visibility = Visibility.Visible;
            firstRunProxy.Mode.SelectedIndex = 2;
            dialog.UpdateLayout();
            if (!firstRunProxy.Mode.IsLoaded || firstRunProxy.Host.Visibility != Visibility.Visible ||
                firstRunProxy.Panel.Visibility != Visibility.Visible)
                throw new InvalidOperationException("First-run proxy controls were not available in the expanded advanced options");
            advanced.Visibility = Visibility.Collapsed;
            firstRunProxy.Host.Text = "127.0.0.1"; firstRunProxy.Port.Text = "18081";
            secret.Password = "synthetic-onboarding-secret";
            await SaveOnboarding();
            var savedDefault = await bridge.Call("config");
            if (savedDefault.GetProperty("username").GetString() != address.Text)
                throw new InvalidOperationException("First-run save did not use the new address as the login");
            if (savedDefault.GetProperty("proxy_mode").GetString() != "http" ||
                savedDefault.GetProperty("proxy_host").GetString() != "127.0.0.1" ||
                savedDefault.GetProperty("proxy_port").GetInt32() != 18081 ||
                !ReferenceEquals(firstRunProxy.Panel.Parent, advanced))
                throw new InvalidOperationException("First-run proxy controls did not persist through the actual account save");
            Program.Trace("Passed: First-run HTTP proxy fields persist per mailbox without network access");
            username.Text = "DOMAIN\\onboard-user"; address.Text = "onboard-custom@example.invalid";
            await SaveOnboarding();
            var savedCustom = await bridge.Call("config");
            if (savedCustom.GetProperty("username").GetString() != username.Text || loginSummary.Visibility != Visibility.Visible ||
                !loginSummary.Text.Contains(username.Text) || advanced.Visibility != Visibility.Collapsed ||
                !ReferenceEquals(username.Parent, advanced) || !ReferenceEquals(loginSummary.Parent, advanced))
                throw new InvalidOperationException("First-run save lost the custom login or moved it outside collapsed advanced options");
            Program.Trace("Passed: First-run edits and saves follow the default login and preserve custom login inside collapsed advanced options");
            presetChoice.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() == "outlook");
            if (firstRunOAuthLogin.Visibility != Visibility.Visible ||
                firstRunConfigurationNotice.Visibility != Visibility.Collapsed || !firstRunOAuthLogin.IsEnabled ||
                secret.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("First-run Outlook must expose the configured browser login without manual-token controls");
            dialog.UpdateLayout();
            var loginPosition = firstRunOAuthLogin.TransformToVisual(dialog).TransformPoint(new Windows.Foundation.Point(0, 0));
            if (loginPosition.X < 0 || loginPosition.X + firstRunOAuthLogin.ActualWidth > dialog.ActualWidth + 1)
                throw new InvalidOperationException("First-run browser login button clipped horizontally");
            Program.Trace("Passed: First-run Outlook uses the configured browser OAuth login and hides manual-token controls");
            Program.Trace("Passed: First-run provider picker includes custom IMAP and editable server/port");
            dialog.Hide();
        }
        await showing;
        // Return through the dispatcher after the native dialog callback unwinds.
        await Task.Yield();
    }
    async Task ReloadMailboxes()
    {
        var config = await bridge.Call("config");
        loadingMailboxes = true;
        try {
            mailboxProfiles.Clear(); savedMailboxes.Items.Clear();
            string Text(string key) => config.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
            var selected = -1;
            foreach (var profile in config.GetProperty("mailboxes").EnumerateArray()) {
                var index = mailboxProfiles.Count; mailboxProfiles.Add(profile.Clone());
                var enabled = !profile.TryGetProperty("monitor_enabled", out var flag) || flag.GetBoolean();
                var mailboxFolder = profile.TryGetProperty("mail_folder", out var mf) ? mf.GetString() : "INBOX";
                savedMailboxes.Items.Add(profile.GetProperty("account").GetString() + " · " + mailboxFolder + (enabled ? L.T(" · 已启用") : L.T(" · 已暂停")));
                if (profile.GetProperty("id").GetString() == Text("selected_mailbox_id")) selected = index;
            }
            savedMailboxes.SelectedIndex = selected;
            harnessPath.Text = Text("harness_path"); account.Text = Text("account"); mailSecret.Password = "";
            var preset = Text("mail_provider");
            mailProvider.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() == (preset.Length == 0 ? "163" : preset));
            providerExplicitlySelected = selected >= 0;
            mailHost.Text = Text("host").Length == 0 ? "imap.163.com" : Text("host");
            mailPort.Text = config.TryGetProperty("port", out var port) ? port.ToString() : "993";
            mailUsername.Text = OptionalMailUsername(Text("account"), Text("username"));
            RefreshMailLogin(account, mailUsername, mailLoginSummary);
            mailFolder.Text = Text("mail_folder").Length == 0 ? "INBOX" : Text("mail_folder");
            mailSecurity.SelectedIndex = Text("security") == "starttls" ? 1 : 0;
            mailProxy.Load(config);
        }
        finally { loadingMailboxes = false; }
        ResetMailboxDrafts();
        UpdateOAuthControls();
    }
    async Task<bool> EnsureLanguage(string code)
    {
        if (L.TryLoad(code)) return true;
        var dialog = new ContentDialog { XamlRoot = layout.XamlRoot,
            Title = L.Bootstrap("安装语言包", "Install language pack", "Instalar paquete de idioma"),
            Content = L.Bootstrap("尚未安装这个语言，是否现在安装？", "This language is not installed. Install it now?", "Este idioma no está instalado. ¿Quieres instalarlo ahora?"),
            PrimaryButtonText = L.Bootstrap("安装", "Install", "Instalar"), CloseButtonText = L.Bootstrap("取消", "Cancel", "Cancelar"), DefaultButton = ContentDialogButton.Primary };
        var decision = testResult != null && languagePromptFixture != null
            ? await languagePromptFixture(dialog) : await dialog.ShowAsync();
        if (decision != ContentDialogResult.Primary) return false;
        languageChoice.IsEnabled = false;
        try {
            while (true) {
                try {
                    detail.Text = L.Bootstrap("正在安装语言包…", "Installing language pack…", "Instalando paquete de idioma…");
                    await bridge.Call("download_language", new { code });
                    if (!L.TryLoad(code)) throw new IOException(L.Bootstrap("语言包校验失败，请重试。", "Language pack verification failed. Please retry.", "No se pudo verificar el paquete de idioma. Inténtalo de nuevo."));
                    return true;
                } catch (Exception error) {
                    var retry = new ContentDialog { XamlRoot = layout.XamlRoot,
                        Title = L.Bootstrap("语言包安装失败", "Language installation failed", "Error al instalar el idioma"),
                        Content = error.Message, PrimaryButtonText = L.Bootstrap("重试", "Retry", "Reintentar"),
                        CloseButtonText = L.Bootstrap("取消", "Cancel", "Cancelar"), DefaultButton = ContentDialogButton.Primary };
                    if (await retry.ShowAsync() != ContentDialogResult.Primary) return false;
                }
            }
        } finally { languageChoice.IsEnabled = true; }
    }

    void ApplyFeatureLabels()
    {
        RefreshCodexChoiceLabels();
        summaryPrompt.Header = L.Bootstrap("总结提示词", "Summary prompt", "Instrucciones de resumen");
        summaryPrompt.PlaceholderText = L.Bootstrap("留空使用内置默认提示词", "Leave blank to use the built-in prompt", "Déjalo en blanco para usar las instrucciones predeterminadas");
        summaryPromptReset.Content = L.Bootstrap("恢复默认", "Restore default", "Restablecer valor predeterminado");
        summaryPromptDescription.Text = L.Bootstrap(
            "留空使用内置默认提示词；自定义内容会作为补充要求，并与六项报告格式一起发送给 AI。",
            "Leave blank to use the built-in prompt. Custom text is added as extra instructions and sent with the six-section report format.",
            "Déjalo en blanco para usar las instrucciones predeterminadas. El texto personalizado se agrega como requisito adicional junto con el formato de seis secciones.");
        multiSummaryButton.Content = L.Bootstrap("多选总结", "Summarize selected", "Resumir selección");
        reportSearchButton.Content = AT("搜索", "Search", "Buscar");
        reportBatchButton.Content = AT("批量操作", "Batch actions", "Acciones en lote") + " ▾";
        finishReportBatch.Content = AT("完成", "Done", "Listo");
        batchDeleteReport.Text = DeleteReportLabel;
        batchExportMail.Text = ExportMailLabel;
        batchTrashOriginal.Text = TrashOriginalLabel;
    }

    async Task ChangeLanguage(string code, bool persist = true)
    {
        try {
            if (!await EnsureLanguage(code)) return;
            if (!L.TryLoad(code)) throw new IOException(L.T("语言包不可用。"));
            if (persist) await bridge.Call("save_language", new { ui_language = code });
            if (!L.Select(code)) throw new IOException(L.T("语言包不可用。"));
        } finally {
            changingLanguage = true;
            languageChoice.SelectedIndex = L.LanguageIndex(L.Code);
            changingLanguage = false;
        }
        changingLanguage = true;
        try {
            L.Apply(Content as UIElement, reports, savedMailboxes, detail, agentTranscript, chatMessages, questionFiles, conversationStatus, senderPolicyAddresses, senderPolicyRecords, senderPolicyStatus);
            // Keep the persistent navigation controls tied to their source
            // identities instead of relying on reverse lookup of translated text.
            foreach (var (source, label) in navigationLabels) {
                label.Text = source == "小秘书" ? AgentLabel : L.T(source);
                label.Language = L.Locale;
            }
            if (currentPageIndex == 4) pageTitle.Text = AgentLabel;
            RefreshServiceButtons();
            ApplyFeatureLabels();
            RenderMigrationWarning();
            savedMailboxes.Header = savedMailboxes.Header is string mailboxHeader ? L.T(mailboxHeader) : savedMailboxes.Header;
            if (!detailIsUserSubject) detail.Text = L.T(detail.Text);
            RefreshMailLogin(account, mailUsername, mailLoginSummary);
            Title = L.T("邮件小秘书"); tray.Text = Title;
            foreach (var item in tray.Commands) item.Text = L.T(item.Text);
            languageChoice.SelectedIndex = L.LanguageIndex(code);
            // Account names are user content; translate only the app's enabled/paused suffix.
            var selected = savedMailboxes.SelectedIndex;
            for (var i = 0; i < mailboxProfiles.Count; i++) {
                var profile = mailboxProfiles[i];
                var enabled = !profile.TryGetProperty("monitor_enabled", out var flag) || flag.GetBoolean();
                var name = profile.GetProperty("account").GetString();
                var mailFolderName = profile.TryGetProperty("mail_folder", out var mf) ? mf.GetString() : "INBOX";
                savedMailboxes.Items[i] = name + " · " + mailFolderName + L.T(enabled ? " · 已启用" : " · 已暂停");
            }
            savedMailboxes.SelectedIndex = selected;
            RefreshAgentLanguage();
            RefreshConversationLanguage();
            RefreshSenderPolicyLanguage();
            RenderSenderPolicyAddresses();
            senderPolicyStatus.Text = L.T(senderPolicyStatus.Text);
            // Relabel folder rows without firing a new report read or resetting the chat.
            relabelingReportRows = true;
            try { RenderReportRows(SelectedReport?.path); }
            finally { relabelingReportRows = false; }
        } finally { changingLanguage = false; }
    }
    void Restore() { AppWindow.Show(); Activate(); }
    async Task Exit()
    {
        if (!await ConfirmLeaveSettings(PageKey(currentPageIndex))) return;
        if (exiting || exitRequested) return;
        exitRequested = true;
        activeDownload?.Cancel();
        updateTimer.Stop();
        searchTimer.Stop();
        Program.Trace("Stopping worker");
        detail.Text = L.T("正在停止后台，请稍候…");
        toggle.IsEnabled = check.IsEnabled = false;
        try { await bridge.Call("shutdown"); await bridge.WaitForExit(); }
        catch (Exception e) { detail.Text = L.T(e.Message); }
        Program.Trace("Disposing tray and worker pipes");
        lifetime.Dispose();
        exiting = true; tray.Visible = false; tray.Dispose(); bridge.Dispose();
        Program.Trace("Exiting application");
        Application.Current.Exit();
    }
    async Task SelfTest()
    {
        var checks = new List<string>();
        void Check(bool ok, string label) {
            if (!ok) throw new InvalidOperationException(label);
            checks.Add(label); Program.Trace("Passed: " + label);
        }
        Check(ErrorFingerprint("2026-12-14T12:34:56+08:00 [HTTP=401]") == "[HTTP=401]", "Error popup dedup keeps diagnostic codes and ignores timestamps");
        PresentError("synthetic HTTP=401", "test-mailbox"); PresentError("synthetic HTTP=401", "test-mailbox");
        Check(recurringErrorPopups.Count == 1, "An unresolved background failure is announced once");
        ClearRecurringErrors("test-mailbox");
        Check(recurringErrorPopups.Count == 0, "A recovered mailbox can announce a later new failure");
        async Task ReportsReady(int count)
        {
            await Refresh();
            var deadline = DateTime.UtcNow.AddSeconds(3);
            while (reports.Items.Count != count && DateTime.UtcNow < deadline)
                await Task.Delay(25);
        }
        try
        {
            Check(UninstallLocalization.Translate("保留配置", "en") == "Keep configuration" &&
                UninstallLocalization.Translate("保留配置", "es") == "Conservar configuración" &&
                UninstallLocalization.Translate("确认删除邮件报告？", "es") == "¿Eliminar los informes de correo?" &&
                UninstallLocalization.Translate("检测到邮件小秘书正在运行，是否退出？", "es") != "检测到邮件小秘书正在运行，是否退出？",
                "Essential offline uninstall controls remain English and Spanish without optional application packs");
            Check(AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized },
                "Main window starts maximized with the standard window presenter");
            AssistantToolsSelfTest(Check);
            await UpdateRecoverySelfTest(Check);
            await SenderPolicySelfTest(Check);
            Program.Trace("Begin offline update transport and stream tests");
            checks.AddRange(await UpdateClient.OfflineTests(fixture!));
            Program.Trace("Offline update transport and stream tests passed");
            Program.Trace("Begin native update dialog tests");
            checks.AddRange(await UpdateDownloadView.OfflineUITests(layout.XamlRoot, fixture!));
            Program.Trace("Native update dialog tests passed");
            Check(UpdateClient.InstalledVersion.Length == 12 && File.Exists(Path.Combine(AppContext.BaseDirectory, "build-version.txt")), "Installed update version comes from actual timestamped build");
            string? runtimePath = null;
            string? winuiPath = null;
            foreach (ProcessModule module in Process.GetCurrentProcess().Modules)
            {
                if (module.ModuleName.Equals("coreclr.dll", StringComparison.OrdinalIgnoreCase))
                    runtimePath = module.FileName;
                if (module.ModuleName.Equals("Microsoft.UI.Xaml.dll", StringComparison.OrdinalIgnoreCase))
                    winuiPath = module.FileName;
            }
            Check(runtimePath != null && winuiPath != null
                && !runtimePath.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase)
                && !winuiPath.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase)
                && !File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"))
                && !File.Exists(Path.Combine(AppContext.BaseDirectory, "Microsoft.UI.Xaml.dll"))
                && File.Exists(Path.Combine(AppContext.BaseDirectory, "Microsoft.WindowsAppRuntime.Bootstrap.dll")),
                "Loaded shared .NET and WinUI modules outside the application directory with official bootstrapper and no obsolete local runtimes");
            Check(mailPresets.Count >= 10 && mailPresets.Exists(p => p.GetProperty("id").GetString() == "custom"),
                "Common mailbox presets and custom IMAP available through bundled bridge");
            Check(savedMailboxes.Items.Count == 2, "Multiple saved accounts populate the native mailbox picker");
            savedMailboxes.SelectedIndex = 1;
            var switchDeadline = DateTime.UtcNow.AddSeconds(3);
            while (account.Text != "second@example.invalid" && DateTime.UtcNow < switchDeadline) await Task.Delay(25);
            Check(account.Text == "second@example.invalid" && mailHost.Text == "imap.second.invalid",
                "Selecting a different saved mailbox loads its own connection without overwriting the other account");
            SelectWorkspacePage(1); await Task.Delay(150);
            Check(mailProxy.Value == "direct", "Existing mailbox without proxy fields retains direct connection by default");
            var proxyAdvanced = (StackPanel)mailProxy.Panel.Parent;
            proxyAdvanced.Visibility = Visibility.Visible;
            mailProxy.Mode.SelectedIndex = 3;
            layout.UpdateLayout();
            Check(mailProxy.Mode.IsLoaded && mailProxy.Host.Parent is StackPanel { Visibility: Visibility.Visible },
                "Expanded native advanced options expose custom proxy controls");
            mailProxy.Port.Text = "70000";
            var rejectedProxyPort = false;
            try { mailProxy.ValidPort(); } catch (InvalidOperationException) { rejectedProxyPort = true; }
            Check(rejectedProxyPort, "Invalid custom proxy port is rejected before saving or connecting");
            mailProxy.Port.Text = "10808";
            proxyAdvanced.Visibility = Visibility.Collapsed;
            Check(mailProxy.Host.Text.Length > 0 && mailProxy.Port.Text.Length > 0,
                "Explicit custom proxy selection supplies editable local proxy defaults");
            mailProxy.Host.Text = "127.0.0.1"; mailProxy.Port.Text = "18082";
            // The offline fixture starts with two credential-free profiles. Seed only
            // this synthetic credential; later proxy-only saves must reuse it.
            mailSecret.Password = "synthetic-proxy-native-secret";
            await SaveMail();
            var proxyProfile = await bridge.Call("config");
            var proxyProfileId = proxyProfile.GetProperty("selected_mailbox_id").GetString();
            Check(proxyProfile.GetProperty("proxy_mode").GetString() == "socks5" &&
                proxyProfile.GetProperty("proxy_port").GetInt32() == 18082 &&
                proxyProfile.GetProperty("mailboxes").GetArrayLength() == 2,
                "Native proxy save persists SOCKS5 settings without adding a duplicate mailbox");
            savedMailboxes.SelectedIndex = 0;
            var proxyDeadline = DateTime.UtcNow.AddSeconds(3);
            while (account.Text != "first@example.invalid" && DateTime.UtcNow < proxyDeadline) await Task.Delay(25);
            Check(mailProxy.Value == "direct", "A second mailbox does not inherit another mailbox's proxy");
            savedMailboxes.SelectedIndex = 1;
            proxyDeadline = DateTime.UtcNow.AddSeconds(3);
            while (account.Text != "second@example.invalid" && DateTime.UtcNow < proxyDeadline) await Task.Delay(25);
            Check(mailProxy.Value == "socks5" && mailProxy.Port.Text == "18082",
                "Returning to a mailbox restores its own proxy controls");
            mailProxy.Mode.SelectedIndex = 1;
            await SaveMail();
            var systemProxyProfile = await bridge.Call("config");
            Check(systemProxyProfile.GetProperty("proxy_mode").GetString() == "system" &&
                systemProxyProfile.GetProperty("selected_mailbox_id").GetString() == proxyProfileId &&
                systemProxyProfile.GetProperty("has_mail_secret").GetBoolean(),
                "System proxy mode persists while mailbox identity and saved credentials are retained");
            mailProxy.Mode.SelectedIndex = 0; await SaveMail();
            Check(mailUsername.Text.Length == 0 && mailLoginSummary.Visibility == Visibility.Collapsed,
                "Stored default login is blank in the native form after profile selection");
            mailUsername.Text = account.Text; // Defensive path: a user or old UI repeated the old address.
            account.Text = "edited-default@example.invalid";
            Check(mailUsername.Text.Length == 0, "Actual native address edit clears a repeated old default login");
            mailSecret.Password = "synthetic-native-secret";
            await SaveMail();
            var savedDefaultLogin = await bridge.Call("config");
            Check(savedDefaultLogin.GetProperty("username").GetString() == "edited-default@example.invalid",
                "Native Save uses the edited address as the actual persisted default login");
            mailUsername.Text = "DOMAIN\\custom-user";
            account.Text = "edited-custom@example.invalid";
            mailSecret.Password = "synthetic-native-secret";
            await SaveMail();
            var savedCustomLogin = await bridge.Call("config");
            Check(savedCustomLogin.GetProperty("username").GetString() == "DOMAIN\\custom-user" &&
                mailUsername.Text == "DOMAIN\\custom-user",
                "Native address edit and Save preserve the actual persisted distinct custom login");
            Check(mailLoginSummary.Visibility == Visibility.Visible && mailLoginSummary.Text.Contains("DOMAIN\\custom-user"),
                "Reloaded custom-login summary reflects the saved login even when advanced options were collapsed");
            Check(mailUsername.Parent is StackPanel { Visibility: Visibility.Collapsed } loginAdvanced &&
                ReferenceEquals(mailLoginSummary.Parent, loginAdvanced),
                "Login control and summary remain inside collapsed advanced options");
            savedMailboxes.SelectedIndex = 0;
            var loginSwitchDeadline = DateTime.UtcNow.AddSeconds(3);
            while (account.Text != "first@example.invalid" && DateTime.UtcNow < loginSwitchDeadline) await Task.Delay(25);
            Check(account.Text == "first@example.invalid" && mailUsername.Text.Length == 0 && mailLoginSummary.Visibility == Visibility.Collapsed,
                "Returning to the default-login profile does not leak the custom login");
            savedMailboxes.SelectedIndex = 1;
            loginSwitchDeadline = DateTime.UtcNow.AddSeconds(3);
            while (account.Text != "edited-custom@example.invalid" && DateTime.UtcNow < loginSwitchDeadline) await Task.Delay(25);
            Check(account.Text == "edited-custom@example.invalid" && mailUsername.Text == "DOMAIN\\custom-user" && mailLoginSummary.Visibility == Visibility.Visible,
                "Returning to the custom-login profile restores its own login in advanced options");
            var loginTestLanguage = L.Code;
            await ChangeLanguage("en");
            Check((string)mailProxy.Mode.Header == "Mail receiving proxy" &&
                (string)mailProxy.Mode.Items[1] == "System proxy" && (string)mailProxy.Host.Header == "Proxy host",
                "Switching to English translates actual proxy controls and choices");
            Check(mailLoginSummary.Text.StartsWith("Custom login username in use: ", StringComparison.Ordinal) &&
                mailLoginSummary.Text.Contains("DOMAIN\\custom-user"),
                "Switching to English refreshes the dynamic custom-login summary without changing the username");
            await ChangeLanguage("zh");
            Check(mailLoginSummary.Text.StartsWith("当前使用自定义登录用户名：", StringComparison.Ordinal) &&
                mailUsername.Text == "DOMAIN\\custom-user",
                "Switching to Chinese refreshes the custom-login summary without changing the username");
            if (loginTestLanguage != "zh") await ChangeLanguage(loginTestLanguage);
            Check(OptionalMailUsername("mixed@example.invalid", "MIXED@example.invalid") == "" &&
                OptionalMailUsername("mixed@example.invalid", "DOMAIN\\custom-user") == "DOMAIN\\custom-user",
                "Case-only default email logins are optional while distinct custom logins are preserved");
            SelectWorkspacePage(0); await Task.Delay(50);
            var savedPreset = mailProvider.SelectedIndex;
            mailProvider.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() == "outlook");
            Check(oauthLoginButton.Visibility == Visibility.Visible && mailSecret.Visibility == Visibility.Collapsed &&
                oauthLoginButton.IsEnabled && oauthConfigurationNotice.Visibility == Visibility.Collapsed,
                "Outlook exposes the configured browser login and hides manual-token controls");
            mailProvider.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() == "qq");
            Check(mailHost.Text == "imap.qq.com" && mailPort.Text == "993", "QQ preset fills editable TLS server settings");
            mailProvider.SelectedIndex = mailPresets.FindIndex(p => p.GetProperty("id").GetString() == "custom");
            mailHost.Text = "imap.example.invalid"; mailPort.Text = "1993";
            mailUsername.Text = "synthetic-login"; mailFolder.Text = "Archive";
            mailSecurity.SelectedIndex = 1;
            Check(oauthLoginButton.Visibility == Visibility.Collapsed && mailSecret.Visibility == Visibility.Visible,
                "Custom mailbox hides provider browser login and keeps password authentication");
            Check(mailHost.Text == "imap.example.invalid" && mailPort.Text == "1993" && mailFolder.Text == "Archive",
                "Custom host port encryption login username folder and OAuth2 controls accept configuration");
            mailProvider.SelectedIndex = savedPreset;
            mailUsername.Text = ""; mailFolder.Text = "INBOX"; mailSecurity.SelectedIndex = 0;
            Check(pageTitle.FontFamily.Source == MailTypography.FontStack &&
                preview.FontFamily.Source == MailTypography.FontStack && account.FontFamily.Source == MailTypography.FontStack,
                "Windows UI font stack applied to headings, controls and report text");
            Check(Desktop.FontSmoothing, "Font smoothing enabled on screenshot desktop");
            using (var installed = new System.Drawing.Text.InstalledFontCollection())
            {
                var families = new List<string>();
                foreach (var family in installed.Families) families.Add(family.Name);
                File.WriteAllText(Path.ChangeExtension(testResult!, ".typography.json"), JsonSerializer.Serialize(new
                {
                    font_stack = MailTypography.FontStack,
                    font_smoothing = Desktop.FontSmoothing,
                    rasterization_scale = layout.XamlRoot.RasterizationScale,
                    installed_families = families
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            var runtime = await bridge.Call("runtime_info");
            Check(!runtime.GetProperty("console_visible").GetBoolean(), "Packaged mail worker runs without a visible console window");
            Check(reports.Items.Count == 1, "Native WinUI 3 window receives synthetic reports through packaged worker");
            var report = (Report)((ListViewItem)reports.Items[0]).Tag;
            Check(report.title == "模拟合同检查" && report.time == "2026-10-17 09:15", "Subject and received time are separate");
            var missingOriginal = new Report(report.path, report.title, report.sender, report.time, report.attachments);
            var missingOriginalRow = MultiSummaryItem(missingOriginal);
            Check(!missingOriginalRow.IsEnabled &&
                ((StackPanel)missingOriginalRow.Content).Children.OfType<TextBlock>()
                    .Any(label => label.Text == L.Bootstrap("缺少原邮件数据，不能选择",
                        "Original email data is missing; this item cannot be selected.",
                        "Faltan los datos del correo original; no se puede seleccionar.")),
                "Multi-summary disables reports without saved original email data and explains why");
            Check(!IsValidMultiSummarySelection(1) && IsValidMultiSummarySelection(2) &&
                IsValidMultiSummarySelection(MaximumMultiSummarySelection) &&
                !IsValidMultiSummarySelection(MaximumMultiSummarySelection + 1),
                "Multi-summary accepts between two and 100 selected emails");
            Check(!CanSelectMultiSummaryItem(report, false, MaximumMultiSummarySelection) &&
                CanSelectMultiSummaryItem(report, true, MaximumMultiSummarySelection),
                "Multi-summary disables new selections at 100 but keeps selected rows enabled for deselection");
            Check(MultiSummarySelectionStatusText(MaximumMultiSummarySelection) ==
                L.Bootstrap("已选满 100 封；取消勾选后可继续选择。",
                    "Limit reached: 100 / 100. Deselect an email to continue.",
                    "Límite alcanzado: 100 / 100. Desmarca un correo para continuar."),
                "Multi-summary shows an explicit limit and deselection hint at 100");
            var limitList = new ListView();
            var selectedAtLimit = new Report("C:/fixture/selected.md", "已选邮件", "", "", null) { original_available = true };
            var unselectedAtLimit = new Report("C:/fixture/unselected.md", "未选邮件", "", "", null) { original_available = true };
            var unavailableAtLimit = new Report("C:/fixture/unavailable.md", "原文缺失", "", "", null);
            var selectedAtLimitRow = new ListViewItem { Tag = selectedAtLimit };
            var unselectedAtLimitRow = new ListViewItem { Tag = unselectedAtLimit };
            var unavailableAtLimitRow = new ListViewItem { Tag = unavailableAtLimit };
            limitList.Items.Add(selectedAtLimitRow);
            limitList.Items.Add(unselectedAtLimitRow);
            limitList.Items.Add(unavailableAtLimitRow);
            UpdateMultiSummaryItemStates(limitList, new[] { selectedAtLimit }, MaximumMultiSummarySelection);
            Check(selectedAtLimitRow.IsEnabled && !unselectedAtLimitRow.IsEnabled && !unavailableAtLimitRow.IsEnabled,
                "At 100 selections, the UI leaves selected items removable and disables all unavailable/new items");
            UpdateMultiSummaryItemStates(limitList, new[] { selectedAtLimit }, MaximumMultiSummarySelection - 1);
            Check(unselectedAtLimitRow.IsEnabled && selectedAtLimitRow.IsEnabled,
                "After deselecting one item, the UI enables another valid item");
            search.Text = "合同.pdf"; await ApplyReportSearch(); await ReportsReady(1);
            Check(reports.Items.Count == 1, "Attachment filename search");
            search.Text = "不存在"; await ReportsReady(1);
            Check(reports.Items.Count == 1, "Typing a search draft does not apply it");
            await ApplyReportSearch(); await ReportsReady(0);
            Check(reports.Items.Count == 0, "Search excludes unmatched reports");
            search.Text = ""; await ApplyReportSearch(); attachment.SelectedIndex = 2; await ReportsReady(0);
            Check(reports.Items.Count == 0, "Attachment filter");
            attachment.SelectedIndex = 0; from.Date = new DateTimeOffset(new DateTime(2026, 10, 18, 12, 0, 0)); await ReportsReady(0);
            Check(reports.Items.Count == 0, "Compact date picker filter");
            from.Date = null; sender.Text = "missing"; await ReportsReady(0);
            Check(reports.Items.Count == 0, "Sender filter");
            sender.Text = ""; await ReportsReady(1);
            var content = await bridge.Call("read_report", new { report.path });
            preview.Text = content.GetString() ?? "";
            Check(preview.Text.Contains("建议回复") && preview.Text.Contains("附件实际内容"), "Full report preview");
            var fixturePreview = preview.Text;
            reportTree.IsChecked = true;
            Check((await bridge.Call("report_view")).GetProperty("report_tree").GetBoolean(),
                "Report tree preference persists independently of editable settings pages");
            await ReportTreePointerSelfTest(Check, report);
            EmlControlsSelfTest(Check, report);
            var syntheticMultiPath = Path.Combine(fixture!, "全部邮箱", "多选总结", "2026-11-06", "合同,邮件.md");
            var multiTreeReport = new Report(syntheticMultiPath, "合同,邮件", "多封邮件", "2026-11-06", null) {
                day = "2026-11-06", is_multi_summary = IsMultiSummaryPath(syntheticMultiPath)
            };
            var syntheticOlderMultiPath = Path.Combine(fixture!, "全部邮箱", "多选总结", "2026-11-05", "较早邮件.md");
            var olderMultiTreeReport = new Report(syntheticOlderMultiPath, "较早邮件", "多封邮件", "2026-11-05", null) {
                day = "2026-11-05", is_multi_summary = IsMultiSummaryPath(syntheticOlderMultiPath)
            };
            reportRows.AddRange(new[] { multiTreeReport, olderMultiTreeReport });
            reportTreePath.Clear(); RenderReportRows();
            Check(multiTreeReport.is_multi_summary &&
                reportFolderRows.Children.OfType<Button>().Any(item => item.Tag is ReportFolder folder && folder.Name == MultiSummaryTreeKey),
                "Report tree exposes a dedicated virtual multi-summary folder under All mailboxes");
            reportTreePath.Add(MultiSummaryTreeKey); RenderReportRows();
            Check(reportFolderRows.Children.OfType<Button>().Select(item => (item.Tag as ReportFolder)?.Name)
                    .SequenceEqual(new[] { "2026-11-06", "2026-11-05" }),
                "Multi-summary tree groups reports by date with newest first");
            Check(IsReportDateFolder("2026-11-06") && !IsReportDateFolder("not-a-date"),
                "Date folders are recognized using the strict ISO calendar format");
            reportTreePath.Add("2026-11-06"); RenderReportRows();
            Check(reports.Items.Count == 1 && reports.Items[0] is ListViewItem { Tag: Report multi } &&
                multi.path == syntheticMultiPath,
                "Multi-summary tree opens the report at its date level without a sender folder");
            reportRows.Remove(multiTreeReport); reportRows.Remove(olderMultiTreeReport);
            reportTreePath.Clear(); RenderReportRows(report.path);
            reportTree.IsChecked = false;
            Check(!(await bridge.Call("report_view")).GetProperty("report_tree").GetBoolean(),
                "Flat report preference persists after disabling the tree");
            Check(reports.Items.Count == 1 && ((ListViewItem)reports.Items[0]).Tag is Report,
                "Report tree toggle restores the flat report list");
            preview.Show("## 1. Summary\n\n**Important**\n\n- first\n- second\n\n[Contact](mailto:demo@example.invalid)\n\n```text\ncode\n```\n\n| Name | Value |\n| --- | --- |\n| A | B |\n\n![remote](https://example.invalid/image.png)\n\n[unsafe](javascript:alert(1))\n\n<script>alert(1)</script>", true);
            Check(preview.HeadingCount == 1 && preview.BoldCount == 1 && preview.ListCount == 1 &&
                preview.LinkCount == 1 && preview.CodeCount == 1 && preview.TableCount == 1,
                "Native Markdown renders headings, bold, lists, safe links, code and tables; image and unsafe link excluded");
            preview.Show("A &amp; B / &#20013;", true);
            var entityStack = (StackPanel)((ScrollViewer)preview.Content).Content;
            var entityBlock = (RichTextBlock)entityStack.Children[0];
            var entityParagraph = (Microsoft.UI.Xaml.Documents.Paragraph)entityBlock.Blocks[0];
            var entityText = new StringBuilder();
            foreach (var inline in entityParagraph.Inlines)
                if (inline is Microsoft.UI.Xaml.Documents.Run run) entityText.Append(run.Text);
            Check(entityText.ToString() == "A & B / 中", "HTML entities decoded into actual native Run text");
            await Task.Delay(80);
            preview.Show(fixturePreview, false);
            await OriginalMailSelfTest(Check);
            await ConversationSelfTest(Check);

            await bridge.Call("interval", new { seconds = 35 });
            var config = await bridge.Call("config");
            Check(config.GetProperty("interval").GetInt32() == 35, "Custom interval reaches backend");
            try { await bridge.Call("interval", new { seconds = 0 }); throw new Exception("Invalid interval accepted"); }
            catch (InvalidOperationException) { checks.Add("Invalid interval rejected"); }
            AppWindow.Hide(); Restore();
            Check(tray.Visible && tray.VerifyNativeState(), "Native shell envelope icon, complete menu commands and window restore");
            await Task.Delay(1000);
            var screenArg = Array.IndexOf(Program.Args, "--screenshot");
            void Capture(string path)
            {
                var bounds = AppWindow.Position; var size = AppWindow.Size;
                using var image = new System.Drawing.Bitmap(size.Width, size.Height);
                using var graphics = System.Drawing.Graphics.FromImage(image);
                graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0, image.Size);
                image.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            if (screenArg >= 0) Capture(Program.Args[screenArg + 1]);
            Check(layout.ActualWidth > 0 && preview.ActualHeight > 100 && reports.ActualHeight > 100,
                "Native window, report list and preview rendered");
            Check(navigation.ActualWidth > 150 && navigation.SelectedIndex == 0 && reportPage.Visibility == Visibility.Visible &&
                reports.ActualHeight > 250 && preview.ActualHeight >= 139 && chatPanel.ActualHeight >= 159 &&
                reportSplitter.ActualHeight > 0 && preview.Visibility == Visibility.Visible && chatPanel.Visibility == Visibility.Visible,
                "Fluent navigation and full height reader preserve both report and chat with a visible divider");
            Check(ConversationComposerVisible(),
                "Chat input and all send/attachment buttons stay fully inside the visible window and reader");
            reportFilters.Visibility = Visibility.Visible;
            await Task.Delay(400);
            Check(from.ActualHeight > 0 && from.ActualHeight < 100 && to.ActualHeight > 0 && to.ActualHeight < 100,
                "Inline report filters render compact date pickers");
            reportFilters.Visibility = Visibility.Collapsed;
            bool Visible(Button button)
            {
                var point = button.TransformToVisual(layout).TransformPoint(new Windows.Foundation.Point(0, 0));
                return button.ActualHeight > 0 && point.Y >= 0 && point.Y + button.ActualHeight <= layout.ActualHeight;
            }
            SelectWorkspacePage(1);
            await Task.Delay(400);
            layout.UpdateLayout();
            Check(Visible(mailSaveButton), "Mail save button visible without scrolling");
            if (screenArg >= 0)
            {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-mailbox.png"));
            }
            SelectWorkspacePage(2);
            await Task.Delay(400);
            layout.UpdateLayout();
            Check(Visible(aiSaveButton), "AI save button visible without scrolling");
            if (screenArg >= 0)
            {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-settings.png"));
            }
            SelectWorkspacePage(3);
            await Task.Delay(400);
            layout.UpdateLayout();
            Check(generalPage.Visibility == Visibility.Visible && generalPage.ActualHeight > 200,
                "General settings page renders inside the workspace");
            if (screenArg >= 0)
            {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-general.png"));
            }
            SelectWorkspacePage(4);
            await Task.Delay(400);
            layout.UpdateLayout();
            foreach (var serviceButton in new[] { toggle, notificationToggle, check })
                Check(serviceButton.Content is StackPanel label && label.Children.OfType<TextBlock>().Any(text => !string.IsNullOrWhiteSpace(text.Text)) &&
                    double.IsNaN(serviceButton.Width), "Service action keeps a visible label and automatic width");
            Check(mailAgentPage.Visibility == Visibility.Visible && mailAgentPage.ColumnDefinitions.Count == 2 &&
                agentConversation.ActualWidth >= 150 && agentScroll.ActualWidth > 300,
                "MailAgent renders as a conversation list beside the persisted chat pane");
            if (screenArg >= 0) {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-mailagent.png"));
            }
            using var workspaceFixture = JsonDocument.Parse("""
                {
                  "path": "C:\\Users\\Benson\\Documents\\MailAgent",
                  "entries": [
                    { "name": "邮件报告", "path": "邮件报告", "is_dir": true },
                    { "name": "会议纪要", "path": "会议纪要", "is_dir": true },
                    { "name": "待办清单.md", "path": "待办清单.md", "is_dir": false }
                  ]
                }
                """);
            agentWorkspaceFixture = () => workspaceFixture.RootElement.Clone();
            var workspaceTask = ShowAgentWorkspace();
            await Task.Delay(500);
            layout.UpdateLayout();
            Check(agentWorkspaceDialog != null, "MailAgent workspace dialog opens in the packaged UI");
            if (screenArg >= 0) {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-workspace.png"));
            }
            agentWorkspaceDialog?.Hide();
            await workspaceTask;
            agentWorkspaceFixture = null;
            await VerifyReplyReviewLayout(Check, screenArg < 0 ? null : name => {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-" + name + ".png"));
            });
            await CaptureAgentRules(Check, screenArg < 0 ? null : () => {
                var path = Program.Args[screenArg + 1];
                Capture(Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-incoming-rules.png"));
            });
            SelectWorkspacePage(0);
            Check(L.Detect("zh-Hant-TW") == "zh" && L.Detect("zh-CN") == "zh" && L.Detect("es-MX") == "es" && L.Detect("en-US") == "en", "Chinese and Spanish system languages select their languages; other languages select English");
            var rawPreview = preview.Text; var rawAccount = account.Text; var rawHost = mailHost.Text;
            var rawModel = model.Text; var rawFolder = folder.Text; var wasRunning = running;
            foreach (var (guideLanguage, guideDirectory) in new[] { ("zh", ""), ("en", "en/"), ("es", "es/"), ("chinglish", "en/") })
            {
                var expectedGuide = "https://benson-yiyan.github.io/benson-mail-assistant/guide/" + guideDirectory;
                Check(OnlineGuide(guideLanguage) == expectedGuide && OnlineGuide(guideLanguage, account: true) == expectedGuide + "#accounts",
                    "Help opens the localized online guide and account section");
            }
            Check(File.Exists(AccountGuidePath) && Path.GetFileName(AccountGuidePath) == "Mail-account-setup-zh.txt", "Chinese local account setup guide packaged and selected");
            await ChangeLanguage("en");
            Check(File.Exists(AccountGuidePath) && Path.GetFileName(AccountGuidePath) == "Mail-account-setup-en.txt", "English local account setup guide selected without opening editor");
            Check(oauthLoginButton.Visibility == Visibility.Collapsed || oauthLoginButton.Content?.ToString() == "Sign in with Microsoft",
                "Browser login label follows interface language");
            Check(Title == "Email Assistant" && account.Header?.ToString() == "Email address" && languageChoice.Header?.ToString() == "Interface language" && savedMailboxes.Header?.ToString() == L.T("已添加的邮箱"), "English labels applied immediately");
            Check(agentRulesButton?.Content?.ToString() == "Incoming mail rules" &&
                agentWorkspaceButton?.Content?.ToString() == "Workspace",
                "MailAgent management buttons change language immediately");
            Check(preview.Text == rawPreview && account.Text == rawAccount && mailHost.Text == rawHost && model.Text == rawModel && folder.Text == rawFolder && running == wasRunning, "Language change preserves report text, inputs and monitoring state");
            config = await bridge.Call("config");
            Check(config.GetProperty("ui_language").GetString() == "en", "Selected report and interface language persisted through bridge");
            using (var pausedEvent = JsonDocument.Parse("{\"status\":\"已暂停\"}")) HandleEvent(pausedEvent.RootElement);
            Check(status.Text == "Paused" && check.IsEnabled, "Translated display preserves raw protocol status handling");
            await ReportsReady(1);
            Check(((Report)((ListViewItem)reports.Items[0]).Tag).title == "模拟合同检查", "English interface preserves original Chinese email subject");
            SelectWorkspacePage(1); await Task.Delay(300);
            if (screenArg >= 0) Capture(Path.Combine(Path.GetDirectoryName(Program.Args[screenArg + 1])!, "native-english-settings.png"));
            await Onboard(true);
            var spanishPreview = preview.Text; var spanishAccount = account.Text; var spanishRunning = running;
            await ChangeLanguage("es");
            Check(agentRulesButton?.Content?.ToString() == "Reglas de correo entrante" &&
                agentWorkspaceButton?.Content?.ToString() == "Espacio de trabajo",
                "MailAgent buttons follow the second live language change");
            Check(Title == "Asistente de correo electrónico" && L.Code == "es" && languageChoice.SelectedIndex == 2,
                "Spanish pack applies application title and language selection immediately");
            config = await bridge.Call("config");
            Check(config.GetProperty("ui_language").GetString() == "es" && File.Exists(AccountGuidePath),
                "Spanish selection persists and provides its account guide");
            Check(preview.Text == spanishPreview && account.Text == spanishAccount && running == spanishRunning,
                "Spanish language change preserves report contents, accounts and monitoring");
            await ChangeLanguage("chinglish");
            config = await bridge.Call("config");
            Check(L.Code == "chinglish" && languageChoice.SelectedIndex == 3 &&
                config.GetProperty("ui_language").GetString() == "chinglish" &&
                L.T("邮件报告") == "喵·瑞泼特斯", "Chinglish picker and bridge persistence use the fourth independent language");
            Check(preview.Text == spanishPreview && account.Text == spanishAccount && running == spanishRunning,
                "Chinglish preserves email content, account inputs and monitoring");
            await ChangeLanguage("zh");
            var promptCount = 0;
            languagePromptFixture = dialog => {
                promptCount++;
                Check(dialog.Content?.ToString() == "尚未安装这个语言，是否现在安装？", "Missing language presents the requested installation confirmation");
                return Task.FromResult(ContentDialogResult.None);
            };
            try { await ChangeLanguage("not-installed-fixture"); }
            finally { languagePromptFixture = null; }
            config = await bridge.Call("config");
            Check(promptCount == 1 && L.Code == "zh" && languageChoice.SelectedIndex == 0 && config.GetProperty("ui_language").GetString() == "zh",
                "Cancelling missing language leaves UI selection and saved preference unchanged without network");
            Check(Title == "邮件小秘书" && account.Header?.ToString() == "邮箱地址", "Switching back to Chinese restores labels");
            SelectWorkspacePage(0);
            Program.Trace("Opening first-run dialog");
            await SettingsPagesSelfTest(Check);
            await Onboard(true);
            checks.Add("First-run native account dialog renders");
            File.WriteAllText(testResult!, JsonSerializer.Serialize(new { ok = true, checks }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) { File.WriteAllText(testResult!, JsonSerializer.Serialize(new { ok = false, checks, error = e.ToString() })); }
        finally { await Exit(); if (fixture != null) Directory.Delete(fixture, true); }
    }
}
