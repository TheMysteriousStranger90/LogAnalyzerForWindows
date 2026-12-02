using LogAnalyzerForWindows.ViewModels;

namespace LogAnalyzerForWindows.Interfaces;

/// <remarks>Members must be called from the UI thread.</remarks>
internal interface IDialogService
{
    Task ShowSettingsDialogAsync(SettingsViewModel viewModel);

    /// <summary>
    /// Asks the user to confirm an action.
    /// </summary>
    /// <param name="title">Dialog title.</param>
    /// <param name="message">The question, including what will happen.</param>
    /// <param name="confirmButtonText">Text of the confirm button, e.g. "Delete".</param>
    /// <param name="isDestructive">Highlights the confirm button and makes Cancel the default button.</param>
    /// <returns>
    /// <see langword="true"/> only when the user confirmed; <see langword="false"/> when cancelled
    /// or when no window is available to ask.
    /// </returns>
    /// <summary>
    /// Asks the user to choose an exported event log file (.evtx).
    /// </summary>
    /// <returns>The local path, or <see langword="null"/> when cancelled or no window is available.</returns>
    Task<string?> PickEvtxFileAsync();

    /// <summary>
    /// Asks the user for a line of text.
    /// </summary>
    /// <returns>The trimmed text; <see langword="null"/> when cancelled, empty, or when no window is available.</returns>
    Task<string?> ShowTextInputDialogAsync(string title, string prompt, string? initialText = null);

    Task<bool> ShowConfirmationDialogAsync(
        string title,
        string message,
        string confirmButtonText = "OK",
        bool isDestructive = false);
}
