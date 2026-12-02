namespace LogAnalyzerForWindows.Models;

/// <summary>
/// A named set of history filters, stored in the settings file. The session is not part of it.
/// </summary>
internal sealed record SavedFilter
{
    public required string Name { get; init; }
    public string? SearchText { get; init; }
    public int? EventId { get; init; }
    public string? Source { get; init; }
    public string? FieldName { get; init; }
    public string? FieldValue { get; init; }
}
