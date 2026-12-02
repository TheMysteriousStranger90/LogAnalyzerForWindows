using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.ViewModels;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Answers every confirmation with <see cref="Answer"/>.
/// </summary>
internal sealed class FakeDialogService : IDialogService
{
    public bool Answer { get; set; }

    public int ConfirmationCount { get; private set; }

    public Task ShowSettingsDialogAsync(SettingsViewModel viewModel) => Task.CompletedTask;

    public Task<bool> ShowConfirmationDialogAsync(
        string title,
        string message,
        string confirmButtonText = "OK",
        bool isDestructive = false)
    {
        ConfirmationCount++;
        return Task.FromResult(Answer);
    }
}
