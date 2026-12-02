using System.Globalization;
using System.Text.Json;
using LogAnalyzerForWindows.Services;
using LogAnalyzerForWindows.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;

namespace LogAnalyzerForWindows.Tests.Services;

public sealed class LogExportServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 3, 4, 5, 6, 7, TimeSpan.Zero);

    private readonly TempDirectory _exportRoot = new();
    private readonly LogExportService _service;

    public LogExportServiceTests()
    {
        // FakeTimeProvider's local time zone is UTC, so the file name is predictable.
        _service = new LogExportService(new FakeTimeProvider(Now), _exportRoot.Path);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ExportLogsAsync_Json_WritesOneArrayThatParsesBack()
    {
        // Arrange
        var logs = new[] { TestLogs.Entry(1), TestLogs.Entry(2, message: "Ошибка доступа") };

        // Act
        var path = await _service.ExportLogsAsync(logs, "JSON", cancellationToken: Ct);

        // Assert
        var json = await File.ReadAllTextAsync(path, Ct);
        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Array, document.RootElement.ValueKind);
        Assert.Equal(2, document.RootElement.GetArrayLength());
        Assert.Equal("Ошибка доступа", document.RootElement[1].GetProperty("Message").GetString());
        Assert.Contains("Ошибка доступа", json, StringComparison.Ordinal); // readable, not \u escapes
    }

    [Fact]
    public async Task ExportLogsAsync_Txt_WritesEntriesOldestFirst()
    {
        // Arrange
        var logs = new[] { TestLogs.Entry(3), TestLogs.Entry(1), TestLogs.Entry(2) };

        // Act
        var path = await _service.ExportLogsAsync(logs, "txt", cancellationToken: Ct);

        // Assert
        var lines = await File.ReadAllLinesAsync(path, Ct);
        Assert.Equal(3, lines.Length);
        Assert.EndsWith("Message 1", lines[0], StringComparison.Ordinal);
        Assert.EndsWith("Message 3", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportLogsAsync_NoFileName_UsesDateFolderAndTime()
    {
        // Act
        var path = await _service.ExportLogsAsync([TestLogs.Entry(1)], "JSON", cancellationToken: Ct);

        // Assert
        Assert.Equal(_exportRoot.Combine("2026-03-04", "logs_050607.json"), path);
    }

    [Fact]
    public async Task ExportLogsAsync_FileNameWithInvalidCharacters_ReplacesThem()
    {
        // Act
        var path = await _service.ExportLogsAsync([TestLogs.Entry(1)], "TXT", "Session:1/2", Ct);

        // Assert
        Assert.Equal("Session_1_2.txt", Path.GetFileName(path));
    }

    [Fact]
    public async Task ExportLogsAsync_NoEntries_Throws()
    {
        // Act and Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ExportLogsAsync([], "TXT", cancellationToken: Ct));
    }

    [Fact]
    public async Task ExportLogsAsync_UnknownFormat_Throws()
    {
        // Act and Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _service.ExportLogsAsync([TestLogs.Entry(1)], "XLSX", cancellationToken: Ct));
    }

    [Fact]
    public async Task ExportLogsAsync_CsvWithRussianCulture_UsesSemicolonsBomAndQuoting()
    {
        // Arrange
        var service = new LogExportService(new FakeTimeProvider(Now), _exportRoot.Path, new CultureInfo("ru-RU"));
        var logs = new[] { TestLogs.Entry(1, message: "Line one\nsays \"hi\"; ok") };

        // Act
        var path = await service.ExportLogsAsync(logs, "CSV", cancellationToken: Ct);

        // Assert
        var bytes = await File.ReadAllBytesAsync(path, Ct);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var text = await File.ReadAllTextAsync(path, Ct);
        Assert.StartsWith("Timestamp;Level;EventId;Source;LogName;Computer;Message\r\n", text, StringComparison.Ordinal);
        Assert.Contains(";\"Line one\nsays \"\"hi\"\"; ok\"\r\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExportLogsAsync_CsvWithEnglishCulture_UsesCommas()
    {
        // Arrange
        var service = new LogExportService(new FakeTimeProvider(Now), _exportRoot.Path, new CultureInfo("en-US"));

        // Act
        var path = await service.ExportLogsAsync([TestLogs.Entry(1)], "CSV", cancellationToken: Ct);

        // Assert
        var lines = await File.ReadAllLinesAsync(path, Ct);
        Assert.Equal("Timestamp,Level,EventId,Source,LogName,Computer,Message", lines[0]);
        Assert.Equal("2026-03-04 10:01:00,Error,1000,TestSource,System,,Message 1", lines[1]);
    }

    [Theory]
    [InlineData("plain", "plain")]
    [InlineData("=HYPERLINK(\"x\")", "\"'=HYPERLINK(\"\"x\"\")\"")]
    [InlineData("+1", "'+1")]
    [InlineData("-cmd", "'-cmd")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData(null, "")]
    public void EscapeCsv_Value_IsQuotedAndFormulasAreNeutralized(string? value, string expected)
    {
        // Act and Assert
        Assert.Equal(expected, LogExportService.EscapeCsv(value, ";"));
    }

    [Fact]
    public async Task ExportLogsAsync_Html_EncodesMarkupAndSummarizes()
    {
        // Arrange
        var logs = new[]
        {
            TestLogs.Entry(1, message: "<script>alert(1)</script>"),
            TestLogs.Entry(2, message: "Ошибка доступа", level: "Warning")
        };

        // Act
        var path = await _service.ExportLogsAsync(logs, "HTML", cancellationToken: Ct);

        // Assert
        Assert.EndsWith(".html", path, StringComparison.Ordinal);
        var html = await File.ReadAllTextAsync(path, Ct);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("Ошибка доступа", html, StringComparison.Ordinal); // readable, not &#x...;
        Assert.Contains("<h2>Levels</h2>", html, StringComparison.Ordinal);
        Assert.Contains("<h2>Entries (2)</h2>", html, StringComparison.Ordinal);
    }

    public void Dispose() => _exportRoot.Dispose();
}
