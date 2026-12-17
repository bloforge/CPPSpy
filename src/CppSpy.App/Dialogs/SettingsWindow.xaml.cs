using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.App.Views.Panels;

namespace CppSpy.App.Dialogs;

public partial class SettingsWindow : Window
{
    private static SettingsWindow? _open;

    private readonly List<SettingsEntry> _entries = new();

    private SettingsWindow(MainWindow owner)
    {
        InitializeComponent();
        _entries.Add(new SettingsEntry("Appearance", "\uE790", new AppearancePage { Host = owner }));
        _entries.Add(new SettingsEntry("Background", "\uE8B9", new BackgroundPage { Host = owner }));
        _entries.Add(new SettingsEntry("Updates and News", "\uE895", new UpdatesPage { Host = owner }));
        _entries.Add(new SettingsEntry("Files", "\uE8B7", new FilesPage { Host = owner }));
        Nav.ItemsSource = _entries;
        Nav.SelectedIndex = 0;
    }

    public static void Show(MainWindow owner)
    {
        if (_open is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        var window = new SettingsWindow(owner) { Owner = owner };
        window.Closed += (_, _) => _open = null;
        _open = window;
        window.Show();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        string query = Search.Text.Trim();
        var shown = new List<SettingsEntry>();
        foreach (var entry in _entries)
        {
            int matches = entry.Page.Filter(query);
            if (query.Length == 0 || matches > 0) shown.Add(entry);
        }
        var previous = Nav.SelectedItem as SettingsEntry;
        Nav.ItemsSource = shown;
        Nav.SelectedItem = previous is not null && shown.Contains(previous) ? previous : shown.FirstOrDefault();
    }

    private void OnNavChanged(object sender, SelectionChangedEventArgs e) =>
        PageHost.Content = (Nav.SelectedItem as SettingsEntry)?.Page;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Close();
        e.Handled = true;
    }
}
