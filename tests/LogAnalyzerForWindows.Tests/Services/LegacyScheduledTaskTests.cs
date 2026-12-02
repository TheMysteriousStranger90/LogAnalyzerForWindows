using LogAnalyzerForWindows.Services;

namespace LogAnalyzerForWindows.Tests.Services;

public sealed class LegacyScheduledTaskTests
{
    [Fact]
    public async Task RunSchtasksAsync_LocalizedErrorMessage_IsReadable()
    {
        // Act: a task that does not exist makes schtasks print an error in the system language.
        var (exitCode, output, error) = await LegacyScheduledTask.RunSchtasksAsync(
            ["/Query", "/TN", $"AzioEventLogAnalyzer.Tests.{Guid.NewGuid():N}"],
            TestContext.Current.CancellationToken);

        // Assert: decoded with the console code page, not as UTF-8 (no replacement characters).
        Assert.NotEqual(0, exitCode);
        var message = (output + error).Trim();
        Assert.NotEmpty(message);
        Assert.DoesNotContain('�', message);
    }
}
