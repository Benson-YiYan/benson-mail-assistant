using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BensonMail;

internal static class WorkerDiagnostics
{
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
