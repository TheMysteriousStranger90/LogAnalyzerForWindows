using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Returns <see cref="Result"/> (or throws <see cref="Error"/>) without reading a file.
/// </summary>
internal sealed class FakeEvtxImportService : IEvtxImportService
{
    public EvtxImportResult Result { get; set; } = new("Import_File_20260304_120000", 0);

    public Exception? Error { get; set; }

    public string? ImportedPath { get; private set; }

    public Task<EvtxImportResult> ImportAsync(string path, IProgress<int>? progress, CancellationToken cancellationToken = default)
    {
        ImportedPath = path;
        return Error is null ? Task.FromResult(Result) : Task.FromException<EvtxImportResult>(Error);
    }
}
