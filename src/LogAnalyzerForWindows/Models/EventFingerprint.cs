using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LogAnalyzerForWindows.Models;

/// <summary>
/// Identifies repeats of the same kind of event: same log, source and event ID, and the same message
/// once the values that change between occurrences (numbers, GUIDs, SIDs, addresses, times) are masked.
/// </summary>
/// <remarks>
/// "The X service terminated with error 1067" and the same service with error 1053 share a fingerprint;
/// another service does not, because its name is part of the message.
/// </remarks>
internal static partial class EventFingerprint
{
    /// <summary>Length of a fingerprint in characters (8 bytes as lowercase hex).</summary>
    public const int Length = 16;

    private const string Placeholder = "#";

    public static string Compute(string? logName, string? source, int? eventId, string? message)
    {
        var key = string.Join(
            '|',
            logName ?? string.Empty,
            source ?? string.Empty,
            eventId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Normalize(message));

        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        return Convert.ToHexStringLower(hash[..(Length / 2)]);
    }

    /// <summary>
    /// Masks the variable parts of a message and folds whitespace and case (to upper case).
    /// </summary>
    internal static string Normalize(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        // Order matters: the specific patterns run before the generic number pattern would split them up.
        var text = GuidPattern().Replace(message, Placeholder);
        text = SidPattern().Replace(text, Placeholder);
        text = HexLiteralPattern().Replace(text, Placeholder);
        text = NumberLikePattern().Replace(text, Placeholder);
        text = WhitespacePattern().Replace(text, " ");

        // Upper case: the result only feeds the hash, and upper-case folding round-trips (CA1308).
        return text.Trim().ToUpperInvariant();
    }

    [GeneratedRegex(@"\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?")]
    private static partial Regex GuidPattern();

    [GeneratedRegex(@"\bS-1-\d+(?:-\d+)+\b")]
    private static partial Regex SidPattern();

    [GeneratedRegex(@"\b0[xX][0-9a-fA-F]+\b")]
    private static partial Regex HexLiteralPattern();

    // A word made of hex digits that contains at least one decimal digit: decimal numbers, parts of dates, times,
    // IP addresses and bare hex values. Words such as "Win32" or "x64" keep their digits (not a whole hex word).
    [GeneratedRegex(@"\b[0-9a-fA-F]*[0-9][0-9a-fA-F]*\b")]
    private static partial Regex NumberLikePattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();
}
