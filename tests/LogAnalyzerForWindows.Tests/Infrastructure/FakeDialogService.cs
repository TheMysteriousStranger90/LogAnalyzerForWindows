using LogAnalyzerForWindows.Interfaces;
using LogAnalyzerForWindows.ViewModels;

namespace LogAnalyzerForWindows.Tests.Infrastructure;

/// <summary>
/// Answers every confirmation with <see cref="Answer"/> and every text prompt with <see cref="TextAnswer"/>.
/// </summary>
internal sealed class FakeDialogService : IDialogService
{
    public bool Answer { get; set; }

    public int ConfirmationCount { get; private set; }

    public string? TextAnswer { get; set; }

    /// <summary>The file "chosen" in the file picker; null = cancelled.</summary>
    public string? PickedFile { get; set; }

    public Task<string?> PickEvtxFileAsync() => Task.FromResult(PickedFile);

    public Task<string?> ShowTextInputDialogAsync(string title, string prompt, string? initialText = null) =>
        Task.FromResult(TextAnswer);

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
