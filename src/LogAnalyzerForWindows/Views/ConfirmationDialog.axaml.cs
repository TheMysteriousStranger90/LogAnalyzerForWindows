using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;

namespace LogAnalyzerForWindows.Views;

/// <summary>
/// A modal question with a confirm and a cancel button. <c>ShowDialog&lt;bool&gt;</c> returns
/// <see langword="true"/> only when the confirm button was pressed; closing the window or Esc means cancel.
/// </summary>
internal sealed partial class ConfirmationDialog : Window
{
    public ConfirmationDialog()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <param name="title">Window title.</param>
    /// <param name="message">The question, including what will happen.</param>
    /// <param name="confirmButtonText">Text of the confirm button, e.g. "Delete".</param>
    /// <param name="isDestructive">
    /// Shows the confirm button in red and makes Cancel the default button, so Enter does not confirm by accident.
    /// </param>
    /// <param name="showCancel"><see langword="false"/> for a plain message with a single button.</param>
    public ConfirmationDialog(string title, string message, string confirmButtonText, bool isDestructive, bool showCancel)
        : this()
    {
        Title = title;

        var messageText = this.FindControl<TextBlock>("MessageText")!;
        var confirmButton = this.FindControl<Button>("ConfirmButton")!;
        var cancelButton = this.FindControl<Button>("CancelButton")!;

        messageText.Text = message;
        confirmButton.Content = confirmButtonText;
        cancelButton.IsVisible = showCancel;

        if (isDestructive)
        {
            confirmButton.Classes.Add("danger");
            cancelButton.IsDefault = true;
        }
        else
        {
            confirmButton.Classes.Add("accent");
            confirmButton.IsDefault = true;
        }
    }

    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
