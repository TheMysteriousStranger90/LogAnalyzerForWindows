using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace LogAnalyzerForWindows.Views;

/// <remarks>
/// The window does not dispose its view model on Closing: closing can be cancelled to minimize to the tray,
/// and monitoring must keep running then. The view model is disposed with the service provider on application exit.
/// </remarks>
internal sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
