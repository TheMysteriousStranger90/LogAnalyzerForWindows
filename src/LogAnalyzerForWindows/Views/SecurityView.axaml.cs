using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace LogAnalyzerForWindows.Views;

internal sealed partial class SecurityView : UserControl
{
    public SecurityView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
