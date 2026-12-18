using System.Windows;
using System.Windows.Input;

namespace CppSpy.App.Dialogs;

public partial class ValueSearchDialog : Window
{
    public ValueSearchDialog(Window owner)
    {
        InitializeComponent();
        Owner = owner;
        Loaded += (_, _) => Query.Focus();
    }

    public string Value => Query.Text.Trim();

    private void OnFind(object sender, RoutedEventArgs e)
    {
        if (Value.Length > 0) DialogResult = true;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Value.Length > 0) DialogResult = true;
    }
}
