using System.Windows;
using System.Windows.Input;

namespace CppSpy.App.Dialogs;

public partial class ListChoiceDialog : Window
{
    public ListChoiceDialog(string title, string prompt, IReadOnlyList<string> items)
    {
        InitializeComponent();
        Title = title;
        Prompt.Text = prompt;
        List.ItemsSource = items;
        List.SelectedIndex = 0;
    }

    public string? Selected => List.SelectedItem as string;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Selected is not null) DialogResult = true;
    }

    private void OnDouble(object sender, MouseButtonEventArgs e) => OnOk(sender, e);
}
