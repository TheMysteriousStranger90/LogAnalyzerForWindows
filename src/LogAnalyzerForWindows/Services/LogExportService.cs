using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Writes entries to <c>Documents\AzioEventLogAnalyzer\&lt;date&gt;\</c> as TXT, JSON, CSV or an HTML report.
/// </summary>
internal sealed class LogExportService : ILogExportService
{
    private const int TopCount = 10;
    private const int TopKindsCount = 20;

    private readonly TimeProvider _timeProvider;
    private readonly string _exportRoot;
    private readonly CultureInfo _culture;
    private readonly Dictionary<string, ExportFormat> _formats;

    public LogExportService(TimeProvider timeProvider)
        : this(
            timeProvider,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AzioEventLogAnalyzer"))
    {
    }

    /// <summary>
    /// For tests: a different export folder and culture (the CSV separator). DI only uses public constructors.
    /// </summary>
    internal LogExportService(TimeProvider timeProvider, string exportRoot, CultureInfo? culture = null)
    {
        _timeProvider = timeProvider;
        _exportRoot = exportRoot;
        _culture = culture ?? CultureInfo.CurrentCulture;
        _formats = new Dictionary<string, ExportFormat>(StringComparer.OrdinalIgnoreCase)
        {
            ["TXT"] = new ExportFormat("txt", WriteTextAsync),
            ["JSON"] = new ExportFormat("json", WriteJsonAsync),
            ["CSV"] = new ExportFormat("csv", WriteCsvAsync),
            ["HTML"] = new ExportFormat("html", WriteHtmlAsync)
        };
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Keep non-ASCII text (e.g. localized event messages) readable instead of \uXXXX escapes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    // Excel detects UTF-8 in a CSV file only by the byte order mark.
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);

    // Encodes markup characters but keeps non-ASCII text (localized messages) readable.
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);

    public async Task<string> ExportLogsAsync(
        IEnumerable<LogEntry> logs,
        string format,
        string? fileName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logs);
        ArgumentException.ThrowIfNullOrWhiteSpace(format);

        if (!_formats.TryGetValue(format, out var exportFormat))
        {
            throw new InvalidOperationException(
                $"Unknown format: {format}. Supported formats: {GetSupportedFormatsDescription()}");
        }

        var sortedLogs = logs.OrderBy(log => log.Timestamp).ToList();
        if (sortedLogs.Count == 0)
        {
            throw new InvalidOperationException("No logs to export.");
        }

        var filePath = GetExportFilePath(exportFormat.Extension, fileName);

        var stream = new FileStream(
            filePath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 64 * 1024,
            useAsync: true);
        await using (stream.ConfigureAwait(false))
        {
            await exportFormat.WriteAsync(stream, sortedLogs, cancellationToken).ConfigureAwait(false);
        }

        return filePath;
    }

    public string GetSupportedFormatsDescription()
    {
        return string.Join(", ", _formats.Keys);
    }

    /// <summary>
    /// One entry per block, in the same form as the real-time monitoring output.
    /// </summary>
    private static async Task WriteTextAsync(Stream stream, IReadOnlyList<LogEntry> logs, CancellationToken cancellationToken)
    {
        var writer = new StreamWriter(stream, Utf8NoBom, leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            foreach (var log in logs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(log.ToString().AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// A single JSON array of entries, so the file can be parsed by any JSON reader.
    /// </summary>
    private static Task WriteJsonAsync(Stream stream, IReadOnlyList<LogEntry> logs, CancellationToken cancellationToken)
    {
        return JsonSerializer.SerializeAsync(stream, logs, JsonOptions, cancellationToken);
    }

    /// <summary>
    /// RFC 4180 with the list separator of the culture (";" in many European cultures), so Excel opens it
    /// with a double click and splits the columns.
    /// </summary>
    private async Task WriteCsvAsync(Stream stream, IReadOnlyList<LogEntry> logs, CancellationToken cancellationToken)
    {
        var separator = _culture.TextInfo.ListSeparator;
        var writer = new StreamWriter(stream, Utf8WithBom, leaveOpen: true) { NewLine = "\r\n" };
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteLineAsync(
                string.Join(separator, "Timestamp", "Level", "EventId", "Source", "LogName", "Computer", "Message")
                    .AsMemory(),
                cancellationToken).ConfigureAwait(false);

            foreach (var log in logs)
            {
                cancellationToken.ThrowIfCancellationRequested();

                string?[] fields =
                [
                    log.Timestamp?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    log.Level,
                    log.EventId?.ToString(CultureInfo.InvariantCulture),
                    log.Source,
                    log.LogName,
                    log.Computer,
                    log.Message
                ];

                var line = string.Join(separator, fields.Select(field => EscapeCsv(field, separator)));
                await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Quotes a CSV field when needed and neutralizes values a spreadsheet would run as a formula.
    /// </summary>
    /// <remarks>
    /// Event data can come from outside (for example, the user name of a failed logon), so a value starting with
    /// =, +, -, @, tab or carriage return gets a leading apostrophe (CSV injection).
    /// </remarks>
    internal static string EscapeCsv(string? value, string separator)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        var needsQuotes = value.Contains(separator, StringComparison.Ordinal) ||
                          value.AsSpan().IndexOfAny('"', '\r', '\n') >= 0;

        return needsQuotes ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    /// <summary>
    /// A self-contained report (inline CSS, no scripts): a summary, the kinds of events, then every entry.
    /// </summary>
    private async Task WriteHtmlAsync(Stream stream, IReadOnlyList<LogEntry> logs, CancellationToken cancellationToken)
    {
        var html = BuildHtmlReport(logs, _timeProvider.GetLocalNow());
        var writer = new StreamWriter(stream, Utf8NoBom, leaveOpen: true);
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteAsync(html.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string BuildHtmlReport(IReadOnlyList<LogEntry> logs, DateTimeOffset generatedAt)
    {
        var inv = CultureInfo.InvariantCulture;
        var html = new StringBuilder(capacity: 1024 + (logs.Count * 300));

        var first = logs.Min(l => l.Timestamp);
        var last = logs.Max(l => l.Timestamp);

        html.Append("""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <title>Event log report</title>
            <style>
            body { font-family: Segoe UI, Arial, sans-serif; margin: 24px; color: #222; }
            h1 { margin-bottom: 4px; } h2 { margin-top: 28px; }
            .meta { color: #666; }
            .summary { display: flex; flex-wrap: wrap; gap: 32px; }
            table { border-collapse: collapse; margin-top: 8px; }
            th, td { border: 1px solid #ddd; padding: 4px 8px; text-align: left; vertical-align: top; }
            th { background: #f3f3f3; }
            td.num { text-align: right; }
            td.msg { white-space: pre-wrap; max-width: 900px; }
            tr.error td.level, tr.auditfailure td.level { color: #c42b1c; font-weight: 600; }
            tr.warning td.level { color: #9d5d00; font-weight: 600; }
            </style>
            </head>
            <body>
            <h1>Event log report</h1>
            """);
        html.Append(inv, $"<p class=\"meta\">Generated {generatedAt:yyyy-MM-dd HH:mm} &middot; {logs.Count} entries");
        if (first is { } from && last is { } to)
        {
            html.Append(inv, $" &middot; {from:yyyy-MM-dd HH:mm:ss} &ndash; {to:yyyy-MM-dd HH:mm:ss}");
        }

        html.Append("</p>\n<div class=\"summary\">\n");

        AppendCountTable(html, "Levels", "Level",
            logs.GroupBy(l => l.Level ?? "Unknown").Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2));
        AppendCountTable(html, "Top sources", "Source",
            logs.Where(l => l.Source is not null).GroupBy(l => l.Source!)
                .Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(TopCount));
        AppendCountTable(html, "Top event IDs", "Event ID",
            logs.Where(l => l.EventId is not null).GroupBy(l => l.EventId!.Value)
                .Select(g => (g.Key.ToString(inv), g.Count())).OrderByDescending(x => x.Item2).Take(TopCount));
        html.Append("</div>\n");

        // Repeats of the same kind of event, the most frequent first.
        var kinds = logs
            .GroupBy(l => l.Fingerprint ?? EventFingerprint.Compute(l.LogName, l.Source, l.EventId, l.Message),
                StringComparer.Ordinal)
            .Select(g => (Latest: g.MaxBy(l => l.Timestamp)!, Count: g.Count()))
            .OrderByDescending(k => k.Count)
            .ThenByDescending(k => k.Latest.Timestamp)
            .Take(TopKindsCount)
            .ToList();

        html.Append(inv, $"<h2>Most frequent kinds of events</h2>\n");
        html.Append("<table><tr><th>Count</th><th>Level</th><th>Source</th><th>Event ID</th><th>Last seen</th><th>Latest message</th></tr>\n");
        foreach (var (latest, count) in kinds)
        {
            html.Append(inv, $"<tr class=\"{LevelClass(latest.Level)}\"><td class=\"num\">{count}</td>");
            html.Append(inv, $"<td class=\"level\">{E(latest.Level)}</td><td>{E(latest.Source)}</td>");
            html.Append(inv, $"<td class=\"num\">{latest.EventId}</td><td>{latest.Timestamp:yyyy-MM-dd HH:mm:ss}</td>");
            html.Append(inv, $"<td class=\"msg\">{E(latest.Message)}</td></tr>\n");
        }

        html.Append("</table>\n");

        html.Append(inv, $"<h2>Entries ({logs.Count})</h2>\n");
        html.Append("<table><tr><th>Time</th><th>Level</th><th>Event ID</th><th>Source</th><th>Message</th></tr>\n");
        foreach (var log in logs)
        {
            html.Append(inv, $"<tr class=\"{LevelClass(log.Level)}\"><td>{log.Timestamp:yyyy-MM-dd HH:mm:ss}</td>");
            html.Append(inv, $"<td class=\"level\">{E(log.Level)}</td><td class=\"num\">{log.EventId}</td>");
            html.Append(inv, $"<td>{E(log.Source)}</td><td class=\"msg\">{E(log.Message)}</td></tr>\n");
        }

        html.Append("</table>\n</body>\n</html>\n");
        return html.ToString();

        static string E(string? value) => value is null ? string.Empty : Html.Encode(value);
    }

    private static void AppendCountTable(
        StringBuilder html,
        string title,
        string column,
        IEnumerable<(string Name, int Count)> rows)
    {
        var inv = CultureInfo.InvariantCulture;
        html.Append(inv, $"<div><h2>{title}</h2><table><tr><th>{column}</th><th>Count</th></tr>\n");
        foreach (var (name, count) in rows)
        {
            html.Append(inv, $"<tr><td>{Html.Encode(name)}</td><td class=\"num\">{count}</td></tr>\n");
        }

        html.Append("</table></div>\n");
    }

    // A fixed set of class names: the level text itself never reaches the markup unencoded.
    private static string LevelClass(string? level) => level switch
    {
        "Error" => "error",
        "Warning" => "warning",
        "AuditFailure" => "auditfailure",
        _ => "other"
    };

    private string GetExportFilePath(string extension, string? customFileName)
    {
        var now = _timeProvider.GetLocalNow();
        var dateFolder = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var targetFolder = Path.Combine(_exportRoot, dateFolder);
        Directory.CreateDirectory(targetFolder);

        string fileName;
        if (string.IsNullOrWhiteSpace(customFileName))
        {
            var timestamp = now.ToString("HHmmss", CultureInfo.InvariantCulture);
            fileName = $"logs_{timestamp}.{extension}";
        }
        else
        {
            var safeFileName = string.Join("_", customFileName.Split(Path.GetInvalidFileNameChars()));

            fileName = safeFileName.EndsWith($".{extension}", StringComparison.OrdinalIgnoreCase)
                ? safeFileName
                : $"{safeFileName}.{extension}";
        }

        return Path.Combine(targetFolder, fileName);
    }

    private sealed record ExportFormat(
        string Extension,
        Func<Stream, IReadOnlyList<LogEntry>, CancellationToken, Task> WriteAsync);
}
