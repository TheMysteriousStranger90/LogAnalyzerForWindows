using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace LogAnalyzerForWindows.Views;

/// <summary>
/// A modal prompt for one line of text. <c>ShowDialog&lt;string?&gt;</c> returns the text, or
/// <see langword="null"/> when cancelled (Cancel, Esc or closing the window).
/// </summary>
internal sealed partial class TextInputDialog : Window
{
    public TextInputDialog()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public TextInputDialog(string title, string prompt, string? initialText)
        : this()
    {
        Title = title;
        this.FindControl<TextBlock>("PromptText")!.Text = prompt;

        var input = this.FindControl<TextBox>("InputBox")!;
        input.Text = initialText;
        Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
    }

    private void OnOkClick(object? sender, RoutedEventArgs e)
    {
        Close(this.FindControl<TextBox>("InputBox")!.Text);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }
}
