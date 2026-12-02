using System.Diagnostics.Eventing.Reader;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Real exported event log files (.evtx) for import tests.
/// </summary>
internal static class TestEvtx
{
    /// <summary>
    /// Exports the newest <paramref name="count"/> events of the System log (no administrator rights needed).
    /// </summary>
    public static string ExportNewestSystemEvents(string folder, int count)
    {
        long newest;
        using (var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName) { ReverseDirection = true }))
        using (var record = reader.ReadEvent())
        {
            newest = record!.RecordId!.Value;
        }

        var path = Path.Combine(folder, "system.evtx");
        EventLogSession.GlobalSession.ExportLog(
            "System", PathType.LogName, $"*[System[EventRecordID > {newest - count}]]", path);
        return path;
    }

    public static int CountEvents(string path)
    {
        using var reader = new EventLogReader(new EventLogQuery(path, PathType.FilePath));
        var count = 0;
        while (true)
        {
            using var record = reader.ReadEvent();
            if (record is null)
            {
                return count;
            }

            count++;
        }
    }
}
