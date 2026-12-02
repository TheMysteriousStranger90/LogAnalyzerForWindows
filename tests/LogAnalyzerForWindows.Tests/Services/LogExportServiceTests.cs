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

    public void Dispose() => _exportRoot.Dispose();
}
