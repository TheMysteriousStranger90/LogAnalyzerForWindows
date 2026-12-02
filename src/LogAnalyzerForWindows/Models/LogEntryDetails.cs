namespace LogAnalyzerForWindows.Models;

/// <summary>
/// The full XML of a stored event, kept out of <see cref="LogEntryEntity"/> so list and statistics queries stay small.
/// </summary>
internal sealed class LogEntryDetails
{
    public int EntryId { get; set; }
    public string Xml { get; set; } = string.Empty;
}
