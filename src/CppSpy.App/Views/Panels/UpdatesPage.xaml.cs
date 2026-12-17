using System.Windows;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public partial class UpdatesPage : SettingsPage
{
    public UpdatesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private void Refresh()
    {
        UpdateSwitch.IsChecked = AppSettings.Shared.CheckForUpdates;
        AnnouncementSwitch.IsChecked = AppSettings.Shared.CheckForAnnouncements;
        CheckNowButton.IsEnabled = AppCommands.CheckForUpdates.CanExecute(null, Host);
        RemoveCopiesButton.IsEnabled = AppCommands.RemoveOldCopies.CanExecute(null, Host);
    }

    private void OnUpdateSwitchClick(object sender, RoutedEventArgs e) => Host.SetCheckForUpdates(UpdateSwitch.IsChecked == true);

    private void OnAnnouncementSwitchClick(object sender, RoutedEventArgs e) => Host.SetWatchAnnouncements(AnnouncementSwitch.IsChecked == true);

    private void OnCheckNowClick(object sender, RoutedEventArgs e) => AppCommands.CheckForUpdates.Execute(null, Host);

    private void OnRemoveCopiesClick(object sender, RoutedEventArgs e) => AppCommands.RemoveOldCopies.Execute(null, Host);

    private void OnLatestClick(object sender, RoutedEventArgs e) => AppCommands.Announcements.Execute(null, Host);
}
