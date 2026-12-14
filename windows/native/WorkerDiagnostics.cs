using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BensonMail;

internal static class WorkerDiagnostics
{
    // Read in bounded chunks; retain only finite categories and numeric facts.
    internal static async Task<string> CaptureStderr(StreamReader reader)
    {
        var tokens = new SortedSet<string>(StringComparer.Ordinal);
        var buffer = new char[4096]; var tail = ""; bool received = false;
        while (true) {
            int length = await reader.ReadAsync(buffer.AsMemory());
            if (length == 0) break;
            received = true;
            var text = tail + new string(buffer, 0, length);
            foreach (var token in StderrFacts(text)) if (tokens.Count < 24) tokens.Add(token);
            tail = text.Length > 128 ? text[^128..] : text;
        }
        return received ? " [WORKER_STDERR" + (tokens.Count == 0 ? "" : "; " + string.Join("; ", tokens)) + "]" : "";
    }
    internal static string[] StderrFacts(string text)
    {
        var result = new List<string>();
        foreach (var type in new[] { "ModuleNotFoundError", "ImportError", "PermissionError", "FileNotFoundError", "TimeoutError", "MemoryError", "OSError", "RuntimeError", "ValueError", "TypeError", "JSONDecodeError" })
            if (text.Contains(type + ":", StringComparison.Ordinal)) result.Add("type=" + type);
        if (text.Contains("[PYI-", StringComparison.Ordinal) || text.Contains("Failed to load Python", StringComparison.Ordinal)) result.Add("WORKER_BOOTLOADER_FAILED");
        foreach (var pattern in new[] { @"\bHTTP(?:=|\s+)([1-5]\d{2})\b", @"\b(?:errno|OS|Win32|winerror|EXIT|SMTP|TLS)=(-?\d{1,10})\b" })
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.CultureInvariant)) {
                result.Add(Regex.Replace(match.Value, @"\s+", "="));
                if (result.Count >= 24) return result.ToArray();
            }
        return result.ToArray();
    }

    static readonly Regex Code = new(@"\A[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant);

    internal static string Message(JsonElement value, string fallback)
    {
        if (value.ValueKind != JsonValueKind.Object) return fallback;
        var detail = Text(value, "detail");
        var message = Text(value, "error");
        var result = detail.Length == 0 ? message : message.Length == 0 || detail.Contains(message, StringComparison.Ordinal)
            ? detail : detail + "\n" + message;
        if (result.Length == 0) result = fallback;
        foreach (var field in new[] { "error_code", "code" }) {
            if (!value.TryGetProperty(field, out var entry)) continue;
            var raw = entry.ValueKind == JsonValueKind.Number ? entry.GetRawText() : Text(value, field);
            if (!Code.IsMatch(raw)) continue;
            var token = $"[{field}={raw}]";
            if (!result.Contains(token, StringComparison.Ordinal)) result += " " + token;
        }
        return result;
    }

    static string Text(JsonElement value, string field) =>
        value.TryGetProperty(field, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : "";

    internal static string Exit(Process process) => process.HasExited
        ? "[exit=" + process.ExitCode.ToString(CultureInfo.InvariantCulture) + "]" : "[WORKER_CONNECTION_CLOSED]";

    internal static string NativeCode(Exception error) => error is Win32Exception windows
        ? $"[{error.GetType().Name}; Win32={windows.NativeErrorCode}; HRESULT=0x{error.HResult:X8}]"
        : $"[{error.GetType().Name}; HRESULT=0x{error.HResult:X8}]";
}
