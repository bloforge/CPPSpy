using System.Windows;

namespace CppSpy.App.Dialogs;

public partial class MultilineDialog : Window
{
    private MultilineDialog(string title, string prompt, string initial, string? hint)
    {
        InitializeComponent();
        Title = title;
        Prompt.Text = prompt;
        Box.Text = initial;
        Hint.Text = hint ?? "";
        Hint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => { Box.Focus(); Box.SelectAll(); };
    }

    public string Value => Box.Text;

    public static string? Ask(Window owner, string title, string prompt, string initial = "", string? hint = null)
    {
        var dialog = new MultilineDialog(title, prompt, initial, hint) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
