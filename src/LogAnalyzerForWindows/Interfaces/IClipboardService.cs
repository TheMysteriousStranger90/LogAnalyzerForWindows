namespace LogAnalyzerForWindows.Interfaces;

/// <remarks>Must be called from the UI thread.</remarks>
internal interface IClipboardService
{
    /// <returns><see langword="false"/> when no window (and so no clipboard) is available.</returns>
    Task<bool> SetTextAsync(string text);
}
