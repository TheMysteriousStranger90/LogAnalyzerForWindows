using CommunityToolkit.Mvvm.ComponentModel;

namespace LogAnalyzerForWindows.ViewModels;

/// <summary>
/// The status bar shared by all sections of the main window. Used from the UI thread only.
/// </summary>
internal sealed partial class StatusViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }
}
