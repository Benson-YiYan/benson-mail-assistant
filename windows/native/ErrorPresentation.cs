using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace BensonMail;

sealed partial class MainWindow
{
    readonly Queue<string> errorPopups = new();
    readonly HashSet<string> recurringErrorPopups = new(StringComparer.Ordinal);
    bool showingErrorPopup;
    string activeErrorPopup = "";
    static string ErrorFingerprint(string value) => Regex.Replace(value,
        @"\b\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:?\d{2})?", "").Trim();
    void PresentError(string message, string? recurringScope = null)
    {
        if (exitRequested || string.IsNullOrWhiteSpace(message)) return;
        message = L.T(message);
        if (detail.Text == L.T("正在处理…")) detail.Text = "";
        if (recurringScope != null && !recurringErrorPopups.Add(recurringScope + "\n" + ErrorFingerprint(message))) return;
        if (testResult != null) return; // Native selftests never block on a real modal.
        if (activeErrorPopup == message || errorPopups.Contains(message)) return;
        errorPopups.Enqueue(message);
        _ = DrainErrorPopups();
    }
    void ClearRecurringErrors(string scope) => recurringErrorPopups.RemoveWhere(value => value.StartsWith(scope + "\n", StringComparison.Ordinal));
    void ClearAllRecurringErrors() => recurringErrorPopups.Clear();
    async Task DrainErrorPopups()
    {
        if (showingErrorPopup || exitRequested) return;
        showingErrorPopup = true;
        try {
            while (errorPopups.Count > 0 && !exitRequested) {
                if (layout.XamlRoot == null) { await Task.Delay(350); continue; }
                activeErrorPopup = errorPopups.Peek();
                var content = new TextBox { Text = activeErrorPopup, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true, MaxHeight = 360, MinWidth = 420, FontFamily = MailTypography.Font };
                ScrollViewer.SetVerticalScrollBarVisibility(content, ScrollBarVisibility.Auto);
                var popup = new ContentDialog { XamlRoot = layout.XamlRoot, FontFamily = MailTypography.Font,
                    Title = AT("操作遇到问题", "An error occurred", "Se produjo un error"), Content = content,
                    CloseButtonText = L.T("知道了"), PrimaryButtonText = AT("复制错误详情", "Copy error details", "Copiar detalles del error") };
                popup.PrimaryButtonClick += (_, args) => {
                    args.Cancel = true;
                    try { var data = new DataPackage(); data.SetText(content.Text); Clipboard.SetContent(data); }
                    catch { /* A clipboard failure must not hide the original error. */ }
                };
                try {
                    await popup.ShowAsync();
                    errorPopups.Dequeue(); activeErrorPopup = "";
                } catch (Exception error) when (
                    error is InvalidOperationException ||
                    error.HResult == unchecked((int)0x8000000E) ||
                    error.HResult == unchecked((int)0x80000019) ||
                    error.Message.Contains("single ContentDialog", StringComparison.OrdinalIgnoreCase)) {
                    // Another application dialog may be open. Preserve this failure and retry once it closes.
                    await Task.Delay(500);
                }
            }
        } catch (Exception error) {
            // Keep a fallback visible without recursively trying to show another broken dialog.
            detail.Text = AT("错误弹窗暂不可用，请查看运行记录。", "The error dialog is unavailable; check the runtime log.", "El diálogo de error no está disponible; consulta el registro.")
                + " " + WorkerDiagnostics.NativeCode(error);
        } finally { showingErrorPopup = false; }
        if (!exitRequested && errorPopups.Count > 0) _ = DrainErrorPopups();
    }
}
