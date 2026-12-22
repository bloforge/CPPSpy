using System.Windows;
using CppSpy.App.Services;
using Microsoft.Win32;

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

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Export Settings", Filter = SharedLookFile.Filter, FileName = "my look.cppspylook" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var written = SharedLookFile.Write(dialog.FileName, SharedLook.From(AppSettings.Shared));
        if (!written.IsOk) Refuse(written.Error!, "Cannot export settings");
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import Settings", Filter = SharedLookFile.Filter };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var look = SharedLookFile.Read(dialog.FileName);
        if (!look.IsOk)
        {
            Refuse(look.Error!, "Cannot import settings");
            return;
        }
        if (MessageBox.Show(Window.GetWindow(this), "Replace your colours, fonts, cursor, motion and background with the ones in this file?", "Import settings", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var fonts = await Task.Run(InstalledFonts.Read);
        Host.ImportLook(look.Value!, fonts.All);
    }

    private void Refuse(string error, string title) => MessageBox.Show(Window.GetWindow(this), error, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    private void OnCrashLogClick(object sender, RoutedEventArgs e) => AppCommands.OpenCrashLog.Execute(null, Host);
}
