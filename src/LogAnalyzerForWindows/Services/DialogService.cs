using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.ViewModels;
using LogAnalyzerForWindows.Views;

namespace LogAnalyzerForWindows.Services;

/// <remarks>Must be called from the UI thread.</remarks>
internal sealed class DialogService : IDialogService
{
    public async Task ShowSettingsDialogAsync(SettingsViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        if (GetMainWindow() is { } owner)
        {
            var settingsWindow = new SettingsWindow(viewModel);
            await settingsWindow.ShowDialog(owner);
        }
    }

    public async Task<bool> ShowConfirmationDialogAsync(
        string title,
        string message,
        string confirmButtonText = "OK",
        bool isDestructive = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        // Without a window to show the question on, the answer is "no": nothing is deleted unconfirmed.
        if (GetMainWindow() is not { } owner)
        {
            return false;
        }

        var dialog = new ConfirmationDialog(title, message, confirmButtonText, isDestructive, showCancel: true);
        return await dialog.ShowDialog<bool>(owner);
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        if (GetMainWindow() is { } owner)
        {
            var dialog = new ConfirmationDialog(title, message, "OK", isDestructive: false, showCancel: false);
            await dialog.ShowDialog<bool>(owner);
        }
    }

    private static Window? GetMainWindow() =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;
}
