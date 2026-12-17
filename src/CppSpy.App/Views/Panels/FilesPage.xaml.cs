using System.Windows;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public partial class FilesPage : SettingsPage
{
    public FilesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        ClearButton.IsEnabled = AppSettings.Shared.Recent.Count > 0;
        AutoPlaySwitch.IsChecked = AppSettings.Shared.SoundAutoPlay;
        LoopSwitch.IsChecked = AppSettings.Shared.SoundLoop;
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        Host.ClearRecent();
        Refresh();
    }

    private void OnAutoPlayClick(object sender, RoutedEventArgs e)
    {
        AppSettings.Shared.SoundAutoPlay = AutoPlaySwitch.IsChecked == true;
        AppSettings.Shared.Save();
    }

    private void OnLoopClick(object sender, RoutedEventArgs e)
    {
        AppSettings.Shared.SoundLoop = LoopSwitch.IsChecked == true;
        AppSettings.Shared.Save();
    }

    private void OnCrashLogClick(object sender, RoutedEventArgs e) => AppCommands.OpenCrashLog.Execute(null, Host);
}
