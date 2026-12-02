using LogAnalyzerForWindows.Models;

namespace LogAnalyzerForWindows.Tests.Models;

public sealed class EventFingerprintTests
{
    private const string Scm = "Service Control Manager";

    [Theory]
    [InlineData("Error 1067 occurred", "ERROR # OCCURRED")]
    [InlineData("Code 0x80070005", "CODE #")]
    [InlineData("Id {3F2504E0-4F89-11D3-9A0C-0305E82C3301} failed", "ID # FAILED")]
    [InlineData("User S-1-5-21-1004336348-1177238915-682003330-512", "USER #")]
    [InlineData("From 192.168.1.20 at 02.12.2026 12:14:56", "FROM #.#.#.# AT #.#.# #:#:#")]
    [InlineData("  Several   spaces\r\n and lines ", "SEVERAL SPACES AND LINES")]
    [InlineData("Win32 service on x64", "WIN32 SERVICE ON X64")]
    public void Normalize_VariableParts_AreMasked(string message, string expected)
    {
        // Act
        var normalized = EventFingerprint.Normalize(message);

        // Assert
        Assert.Equal(expected, normalized);
    }

    [Fact]
    public void Compute_SameServiceDifferentErrorCode_SameFingerprint()
    {
        // Act
        var first = EventFingerprint.Compute("System", Scm, 7023, "The X service terminated with error 1067.");
        var second = EventFingerprint.Compute("System", Scm, 7023, "The X service terminated with error 1053.");

        // Assert
        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData("System", Scm, 7023, "The Y service terminated with error 1067.")]
    [InlineData("System", Scm, 7024, "The X service terminated with error 1067.")]
    [InlineData("System", "Other", 7023, "The X service terminated with error 1067.")]
    [InlineData("Application", Scm, 7023, "The X service terminated with error 1067.")]
    public void Compute_DifferentKindOfEvent_DifferentFingerprint(string logName, string source, int eventId, string message)
    {
        // Arrange
        var reference = EventFingerprint.Compute("System", Scm, 7023, "The X service terminated with error 1067.");

        // Act
        var other = EventFingerprint.Compute(logName, source, eventId, message);

        // Assert
        Assert.NotEqual(reference, other);
    }

    [Fact]
    public void Compute_AnyEvent_Returns16LowercaseHexCharacters()
    {
        // Act
        var fingerprint = EventFingerprint.Compute(null, null, null, null);

        // Assert
        Assert.Matches("^[0-9a-f]{16}$", fingerprint);
    }
}
