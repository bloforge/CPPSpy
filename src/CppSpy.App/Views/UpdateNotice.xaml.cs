using System.Windows;
using System.Windows.Controls;

namespace CppSpy.App.Views;

public partial class UpdateNotice : UserControl
{
    public UpdateNotice()
    {
        InitializeComponent();
    }

    public event Action? UpdateRequested;
    public event Action? LaterRequested;

    public void Show(string version, string localVersion, string notes)
    {
        Heading.Text = $"CPPSpy {version} is available";
        LocalLine.Text = $"you have {localVersion}";
        Notes.Text = notes.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        Notes.ScrollToHome();
        SetDownloading(false);
        Visibility = Visibility.Visible;
    }

    public void Hide()
    {
        SetDownloading(false);
        Visibility = Visibility.Collapsed;
    }

    public void SetDownloading(bool downloading)
    {
        Actions.Visibility = downloading ? Visibility.Collapsed : Visibility.Visible;
        Downloading.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnUpdate(object sender, RoutedEventArgs e) => UpdateRequested?.Invoke();

    private void OnLater(object sender, RoutedEventArgs e) => LaterRequested?.Invoke();
}
