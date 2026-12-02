using Avalonia.Controls;

namespace LogAnalyzerForWindows.Interfaces;

internal interface ITrayIconService
{
    void Initialize(Window mainWindow);
    void MinimizeToTray();
    void ShowWindow();
    event Action? ExitRequested;
}
