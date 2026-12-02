namespace LogAnalyzerForWindows.Database;

/// <summary>
/// Turns what the user typed into a safe FTS5 MATCH expression.
/// </summary>
/// <remarks>
/// Every word becomes a quoted prefix term (<c>"word"*</c>) and all words must match, so "disk err" finds
/// "Disk error". Quoting keeps FTS5 operators and punctuation typed by the user from being interpreted.
/// The expression is passed to SQLite as a parameter.
/// </remarks>
internal static class FullTextQuery
{
    /// <returns>The MATCH expression, or <see langword="null"/> when the text has no letters or digits to search for.</returns>
    public static string? Build(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var terms = text
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Any(char.IsLetterOrDigit))
            .Select(word => "\"" + word.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"*")
            .ToList();

        return terms.Count == 0 ? null : string.Join(" AND ", terms);
    }
}
