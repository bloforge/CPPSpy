using System.IO;
using System.Windows;
using System.Windows.Controls;
using CppSpy.Core;

namespace CppSpy.App.Views;

public partial class WelcomeView : UserControl
{
    public WelcomeView() => InitializeComponent();

    public event Action? OpenRequested;
    public event Action? OpenProjectRequested;
    public event Action<string>? RecentRequested;

    public void SetRecent(IEnumerable<string> paths)
    {
        var items = paths.Select(p => new { Path = p, Name = System.IO.Path.GetFileName(p), Folder = PathDisplay.Mask(System.IO.Path.GetDirectoryName(p)) })
                         .Where(i => i.Name.Length > 0).Take(8).ToList();
        RecentList.ItemsSource = items;
        RecentTitle.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
    private void OnOpenProject(object sender, RoutedEventArgs e) => OpenProjectRequested?.Invoke();

    private void OnRecent(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && File.Exists(path)) RecentRequested?.Invoke(path);
    }
}
