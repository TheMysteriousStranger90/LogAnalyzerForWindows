namespace LogAnalyzerForWindows.Models;

/// <param name="DeletedByAge">Entries older than the kept period.</param>
/// <param name="DeletedBySize">The oldest entries deleted to get under the size limit.</param>
/// <param name="Compacted">Whether the file was compacted (VACUUM) afterwards.</param>
/// <param name="SizeBytes">The database size after the run.</param>
internal sealed record RetentionResult(int DeletedByAge, int DeletedBySize, bool Compacted, long SizeBytes)
{
    public int Deleted => DeletedByAge + DeletedBySize;
}
