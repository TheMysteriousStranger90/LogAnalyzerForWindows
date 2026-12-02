using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

internal sealed class FakeClipboardService : IClipboardService
{
    public string? Text { get; private set; }

    public Task<bool> SetTextAsync(string text)
    {
        Text = text;
        return Task.FromResult(true);
    }
}
