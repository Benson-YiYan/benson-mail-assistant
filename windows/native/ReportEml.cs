using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinRT.Interop;
using Windows.Storage.Pickers;

namespace BensonMail;

sealed partial class MainWindow
{
    async Task ExportMail(Report report)
    {
        var picker = new FileSavePicker { SuggestedFileName = SafeMailExportName(report.title) };
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeChoices.Add(AT("邮件文件", "Email file", "Archivo de correo"), new List<string> { ".eml" });
        var file = await picker.PickSaveFileAsync();
        if (file == null) return;
        await Assistant("export_eml", new { path = report.path, destination = file.Path, overwrite = true });
        detail.Text = AT("邮件已导出：", "Email exported: ", "Correo exportado: ") + file.Path;
    }

    async Task ExportSelectedMail()
    {
        if (reportBatchBusy) return;
        var selected = reportRows.Where(report => batchReportPaths.Contains(report.path)).ToArray();
        if (selected.Length == 0) return;
        var picker = new FolderPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add("*");
        var directory = await picker.PickSingleFolderAsync();
        if (directory == null) return;
        reportBatchBusy = true;
        UpdateReportBatchToolbar();
        try {
            var result = await Assistant("batch_report_action", new {
                operation = "export_eml", paths = selected.Select(report => report.path).ToArray(), directory = directory.Path
            });
            var completed = AgentItems(result, "completed").Count();
            var failures = AgentItems(result, "failures").Select(item => {
                var report = selected.FirstOrDefault(row => string.Equals(row.path, JsonText(item, "path"), StringComparison.OrdinalIgnoreCase));
                return (report?.title ?? Path.GetFileName(JsonText(item, "path"))) + " · " + JsonText(item, "error");
            });
            // Exporting leaves the reports and the user's batch selection intact.
            detail.Text = AT($"已导出 {completed} 封邮件", $"Exported {completed} emails", $"Se exportaron {completed} correos")
                + "\n" + directory.Path + "\n" + string.Join("\n", failures);
        } finally {
            reportBatchBusy = false;
            UpdateReportBatchToolbar();
        }
    }

    void EmlControlsSelfTest(Action<bool, string> check, Report report)
    {
        // Inspect the built logical tree without invoking pickers or reading real notes.
        static IEnumerable<Button> Buttons(UIElement? element)
        {
            if (element == null) yield break;
            if (element is Button button) yield return button;
            IEnumerable<UIElement> children = element switch {
                Panel panel => panel.Children,
                Border { Child: UIElement child } => new[] { child },
                ContentControl { Content: UIElement child } => new[] { child },
                _ => Array.Empty<UIElement>()
            };
            foreach (var child in children)
                foreach (var buttonChild in Buttons(child)) yield return buttonChild;
        }
        var agentButtons = Buttons(mailAgentPage).ToArray();
        var notesButton = agentButtons.FirstOrDefault(button => button.Content as string == AT("记忆与指令", "Memory & instructions", "Memoria e instrucciones"));
        check(notesButton != null && notesButton.Parent is StackPanel header &&
            header.Children.IndexOf(notesButton) < header.Children.IndexOf(agentReviewButton),
            "Memory and instructions editor button is mounted before Reply Review");
        check(agentButtons.Select(button => button.Flyout).OfType<MenuFlyout>()
            .SelectMany(menu => menu.Items.OfType<MenuFlyoutSubItem>()).Any(item =>
                item.Text == AT("更新记忆", "Update memory", "Actualizar memoria") && item.Items.Count == 3),
            "Assistant options expose all three memory-update modes");
        check(ReportActionsMenu(report).Items.OfType<MenuFlyoutItem>().Any(item => item.Text == ExportMailLabel),
            "Report context menu offers email export");
        check(reportBatchButton.Flyout is MenuFlyout batch && batch.Items.Contains(batchExportMail),
            "Report batch menu offers email export without replacing existing actions");
        var template = Path.Combine(Path.GetTempPath(), "synthetic-template.eml");
        using var rule = JsonDocument.Parse(JsonSerializer.Serialize(new {
            enabled = true, field = "sender", comparison = "contains", value = "example.invalid", action = "reply",
            reply_mode = "eml", reply_eml_path = template, remind = true
        }));
        var editor = BuildAgentRuleEditor(rule.RootElement, () => { });
        var serialized = JsonSerializer.SerializeToElement(editor.Data());
        check(editor.Valid() && serialized.GetProperty("reply_mode").GetString() == "eml" &&
            serialized.GetProperty("reply_eml_path").GetString() == template,
            "EML automatic reply mode and snapshot path survive rule editing");
        var snapshot = Path.Combine(Path.GetTempPath(), "saved-template-snapshot.eml");
        editor.Saved(JsonSerializer.SerializeToElement(new { reply_eml_path = snapshot }));
        check(JsonSerializer.SerializeToElement(editor.Data()).GetProperty("reply_eml_path").GetString() == snapshot,
            "Saved EML reply rules use the app-owned snapshot on subsequent saves");
        using var missing = JsonDocument.Parse("{\"enabled\":true,\"field\":\"sender\",\"comparison\":\"contains\",\"value\":\"example.invalid\",\"action\":\"reply\",\"reply_mode\":\"eml\"}");
        check(!BuildAgentRuleEditor(missing.RootElement, () => { }).Valid(),
            "EML automatic reply requires a selected template");
        using var attachmentOnly = JsonDocument.Parse(JsonSerializer.Serialize(new {
            recipient = "recipient@example.invalid", subject = "EML template", body = "", eml_template = template,
            imported_attachments = new[] { "document.pdf" }
        }));
        check(ReplyReviewEdit.From(attachmentOnly.RootElement).Valid,
            "Reply review permits a valid attachment-only EML template without inventing body text");
        check(!new ReplyReviewEdit("recipient@example.invalid", "Subject", "", Array.Empty<string>()).Valid,
            "A handwritten reply still requires a body");
    }

    internal static string SafeMailExportName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string(title.Where(character => !invalid.Contains(character) && !char.IsControl(character)).ToArray()).Trim(' ', '.');
        if (name.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)) name = name[..^4].Trim(' ', '.');
        if (name.Length > 100) name = name[..100].Trim(' ', '.');
        // FileSavePicker adds the .eml extension selected above.
        return name.Length == 0 ? "email" : name;
    }
}
