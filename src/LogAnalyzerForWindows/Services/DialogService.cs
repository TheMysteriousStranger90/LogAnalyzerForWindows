using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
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

        var dialog = new ConfirmationDialog(title, message, confirmButtonText, isDestructive);
        return await dialog.ShowDialog<bool>(owner);
    }

    public async Task<string?> PickEvtxFileAsync()
    {
        if (GetMainWindow() is not { } owner)
        {
            return null;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose an event log file",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Event log files (*.evtx)") { Patterns = ["*.evtx"] }]
        });

        return files is [var file] ? file.TryGetLocalPath() : null;
    }

    public async Task<string?> ShowTextInputDialogAsync(string title, string prompt, string? initialText = null)
    {
        if (GetMainWindow() is not { } owner)
        {
            return null;
        }

        var dialog = new TextInputDialog(title, prompt, initialText);
        var text = await dialog.ShowDialog<string?>(owner);
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    private static Window? GetMainWindow() =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;
}
