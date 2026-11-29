using System.Windows;

namespace CppSpy.App.Dialogs;

public partial class InputDialog : Window
{
    private readonly Func<string, string?>? _validate;

    private InputDialog(string title, string prompt, string initial, string? hint, Func<string, string?>? validate)
    {
        InitializeComponent();
        Title = title;
        Prompt.Text = prompt;
        Box.Text = initial;
        Hint.Text = hint ?? "";
        Hint.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
        _validate = validate;
        Loaded += (_, _) => { Box.Focus(); Box.SelectAll(); };
    }

    public string Value => Box.Text;

    public static string? Ask(Window owner, string title, string prompt, string initial = "", string? hint = null,
                              Func<string, string?>? validate = null)
    {
        var dialog = new InputDialog(title, prompt, initial, hint, validate) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_validate?.Invoke(Box.Text) is { } error)
        {
            Hint.Text = error;
            Hint.Visibility = Visibility.Visible;
            Hint.Foreground = System.Windows.Media.Brushes.IndianRed;
            return;
        }
        DialogResult = true;
    }
}
