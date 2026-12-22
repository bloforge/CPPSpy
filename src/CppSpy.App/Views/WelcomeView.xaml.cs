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
    public event Action<string>? RecoverRequested;

    private string? _recoveryPath;

    public void SetRecovery(string? path)
    {
        _recoveryPath = path is not null && File.Exists(path) ? path : null;
        RecoveryName.Text = _recoveryPath is null ? "" : PathDisplay.Mask(_recoveryPath);
        RecoveryPanel.Visibility = _recoveryPath is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetRecent(IEnumerable<string> paths)
    {
        var items = paths.Select(p => new { Path = p, Name = System.IO.Path.GetFileName(p), Folder = PathDisplay.Mask(System.IO.Path.GetDirectoryName(p)), Icon = IconOf(p), IsPackage = IsPackage(p) })
                         .Where(i => i.Name.Length > 0).Take(8).ToList();
        RecentList.ItemsSource = items;
        RecentTitle.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static string IconOf(string path) => System.IO.Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".cppspy" => "\uE8B7",
        _ when IsPackage(path) => "",
        _ => "\uE8A5",
    };

    private static bool IsPackage(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() is ".apk" or ".aab" or ".xapk" or ".apks" or ".apkm";

    private void OnOpen(object sender, RoutedEventArgs e) => OpenRequested?.Invoke();
    private void OnOpenProject(object sender, RoutedEventArgs e) => OpenProjectRequested?.Invoke();

    private void OnRecover(object sender, RoutedEventArgs e)
    {
        if (_recoveryPath is not null && File.Exists(_recoveryPath)) RecoverRequested?.Invoke(_recoveryPath);
    }

    private void OnRecent(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && File.Exists(path)) RecentRequested?.Invoke(path);
    }
}
