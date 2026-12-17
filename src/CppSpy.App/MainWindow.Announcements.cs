using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using CppSpy.Core;

namespace CppSpy.App;

public partial class MainWindow
{
    private const string AnnouncementsRefsUrl = "https://github.com/bloforge/cppspy.git/info/refs?service=git-upload-pack";
    private const string AnnouncementsFileUrl = "https://raw.githubusercontent.com/bloforge/cppspy/{commit}/docs/Announcements.md";
    private static readonly HttpClient AnnouncementHttp = CreateAnnouncementClient();
    private readonly AnnouncementFeed _announcements = new(AnnouncementHttp, AnnouncementsRefsUrl, AnnouncementsFileUrl);
    private readonly DispatcherTimer _announcementTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool _announcementsWired;
    private bool _announcementCheckRunning;
    private AnnouncementDocument? _shownAnnouncement;
    private bool _shownAnnouncementIsNew;

    private static HttpClient CreateAnnouncementClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CPPSpy");
        return client;
    }

    private void StartWatchingAnnouncements()
    {
        AnnouncementsWatchMenu.IsChecked = _settings.CheckForAnnouncements;
        if (!_settings.CheckForAnnouncements || Environment.GetEnvironmentVariable("CPPSPY_SHOT") is not null) return;
        _announcementTimer.Tick -= OnAnnouncementTick;
        _announcementTimer.Tick += OnAnnouncementTick;
        OnAnnouncementTick(this, EventArgs.Empty);
        _announcementTimer.Start();
    }

    private async void OnAnnouncementTick(object? sender, EventArgs e)
    {
        if (_announcementCheckRunning) return;
        _announcementCheckRunning = true;
        Result<AnnouncementDocument?> result;
        try
        {
            result = await _announcements.FetchAsync(conditional: true);
        }
        finally
        {
            _announcementCheckRunning = false;
        }
        if (!result.IsOk || result.Value is not { } document) return;

        if (_settings.AnnouncementHash is null)
        {
            _settings.AnnouncementHash = document.Hash;
            _settings.Save();
            return;
        }
        if (document.Hash != _settings.AnnouncementHash && document.Hash != _shownAnnouncement?.Hash)
            ShowAnnouncement(document, isNew: true);
    }

    private async Task ShowAnnouncementsNowAsync()
    {
        StatusState.Text = "checking announcements";
        var result = await _announcements.FetchAsync(conditional: false);
        StatusState.Text = "ready";
        if (!result.IsOk)
            MessageBox.Show(this, result.Error ?? "could not check announcements", "Announcements", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (result.Value is not { } document || document.Markdown.Trim().Length == 0)
            MessageBox.Show(this, "there are no announcements", "Announcements", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            ShowAnnouncement(document, isNew: false);
    }

    private void ShowAnnouncement(AnnouncementDocument document, bool isNew)
    {
        if (!_announcementsWired)
        {
            AnnouncementOverlay.Closed += CloseAnnouncement;
            _announcementsWired = true;
        }
        _shownAnnouncement = document;
        _shownAnnouncementIsNew = isNew;
        AnnouncementOverlay.Show(document.Markdown);
    }

    private void CloseAnnouncement()
    {
        if (_shownAnnouncementIsNew && _shownAnnouncement is { } document)
        {
            _settings.AnnouncementHash = document.Hash;
            _settings.Save();
        }
        _shownAnnouncement = null;
        AnnouncementOverlay.Hide();
    }

    private void OnToggleAnnouncementsWatch(object sender, RoutedEventArgs e) => SetWatchAnnouncements(AnnouncementsWatchMenu.IsChecked);

    internal void SetWatchAnnouncements(bool watch)
    {
        _settings.CheckForAnnouncements = watch;
        _settings.Save();
        AnnouncementsWatchMenu.IsChecked = watch;
        if (watch)
            StartWatchingAnnouncements();
        else
            _announcementTimer.Stop();
    }
}
