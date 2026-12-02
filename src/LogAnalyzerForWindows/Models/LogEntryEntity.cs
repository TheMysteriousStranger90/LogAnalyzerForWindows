namespace LogAnalyzerForWindows.Models;

internal sealed class LogEntryEntity
{
    public int Id { get; set; }
    public long? RecordId { get; set; }
    public string? LogName { get; set; }
    public DateTime? Timestamp { get; set; }
    public string? Level { get; set; }
    public string? Message { get; set; }
    public int? EventId { get; set; }
    public string? Source { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? SessionId { get; set; }
    public string? Computer { get; set; }
    public string? Fingerprint { get; set; }
    public string? EventDataJson { get; set; }
    public LogEntryDetails? Details { get; set; }
}
