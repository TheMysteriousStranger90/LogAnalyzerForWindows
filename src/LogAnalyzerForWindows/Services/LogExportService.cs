using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Services;

/// <summary>
/// Writes entries to <c>Documents\AzioEventLogAnalyzer\&lt;date&gt;\</c> as TXT or JSON.
/// </summary>
internal sealed class LogExportService : ILogExportService
{
    private readonly TimeProvider _timeProvider;
    private readonly string _exportRoot;

    public LogExportService(TimeProvider timeProvider)
        : this(
            timeProvider,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AzioEventLogAnalyzer"))
    {
    }

    /// <summary>
    /// For tests: a different export folder. DI only uses public constructors.
    /// </summary>
    internal LogExportService(TimeProvider timeProvider, string exportRoot)
    {
        _timeProvider = timeProvider;
        _exportRoot = exportRoot;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Keep non-ASCII text (e.g. localized event messages) readable instead of \uXXXX escapes.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly Dictionary<string, ExportFormat> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TXT"] = new ExportFormat("txt", WriteTextAsync),
        ["JSON"] = new ExportFormat("json", WriteJsonAsync)
    };

    public async Task<string> ExportLogsAsync(
        IEnumerable<LogEntry> logs,
        string format,
        string? fileName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(logs);
        ArgumentException.ThrowIfNullOrWhiteSpace(format);

        if (!Formats.TryGetValue(format, out var exportFormat))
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
        return string.Join(", ", Formats.Keys);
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
