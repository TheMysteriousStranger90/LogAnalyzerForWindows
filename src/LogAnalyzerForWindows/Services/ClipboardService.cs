using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using LogAnalyzerForWindows.Interfaces;

namespace LogAnalyzerForWindows.Services;

/// <remarks>Must be called from the UI thread.</remarks>
internal sealed class ClipboardService : IClipboardService
{
    public async Task<bool> SetTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var window = Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;

        if (TopLevel.GetTopLevel(window)?.Clipboard is not { } clipboard)
        {
            return false;
        }

        await clipboard.SetTextAsync(text);
        return true;
    }
}
