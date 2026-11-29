using System.Windows;
using CppSpy.App.Services;

namespace CppSpy.App;

public partial class MainWindow
{
    private UpdateInfo? _pendingUpdate;
    private bool _updateWired;
    private bool _updateRunning;
    private bool _checkingForUpdates;

    private async Task CheckForUpdatesOnStartAsync()
    {
        UpdateOnStartMenu.IsChecked = _settings.CheckForUpdates;
        if (UpdateChecker.PreviewRequested)
        {
            ShowUpdate(UpdateChecker.Preview);
            return;
        }
        if (!_settings.CheckForUpdates || Environment.GetEnvironmentVariable("CPPSPY_SHOT") is not null) return;
        _checkingForUpdates = true;
        var check = await UpdateChecker.CheckAsync();
        _checkingForUpdates = false;
        if (check.Update is { } update && update.Tag != _settings.DismissedUpdate) ShowUpdate(update);
    }

    private async Task CheckForUpdatesNowAsync()
    {
        if (UpdateChecker.PreviewRequested)
        {
            ShowUpdate(UpdateChecker.Preview);
            return;
        }
        _checkingForUpdates = true;
        StatusState.Text = "checking for updates";
        var check = await UpdateChecker.CheckAsync();
        _checkingForUpdates = false;
        StatusState.Text = "ready";
        if (!check.Succeeded)
            MessageBox.Show(this, "could not check for updates", "Check for updates", MessageBoxButton.OK, MessageBoxImage.Warning);
        else if (check.Update is { } update)
            ShowUpdate(update);
        else
            MessageBox.Show(this, "you have the latest version", "Check for updates", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private bool CanCheckForUpdates => !_checkingForUpdates && !_updateRunning;

    private void ShowUpdate(UpdateInfo update)
    {
        if (!_updateWired)
        {
            UpdateOverlay.UpdateRequested += async () => await InstallUpdateAsync();
            UpdateOverlay.LaterRequested += DismissUpdate;
            _updateWired = true;
        }
        _pendingUpdate = update;
        UpdateOverlay.Show(update.Version, UpdateChecker.LocalVersion, update.Notes);
    }

    private void HideUpdate()
    {
        _pendingUpdate = null;
        UpdateOverlay.Hide();
    }

    private void DismissUpdate()
    {
        if (_pendingUpdate is { IsPreview: false } update)
        {
            _settings.DismissedUpdate = update.Tag;
            _settings.Save();
        }
        HideUpdate();
    }

    private async Task InstallUpdateAsync()
    {
        if (_pendingUpdate is not { } update || _updateRunning) return;
        if (update.IsPreview)
        {
            HideUpdate();
            return;
        }
        if (!ConfirmCloseWorkspace()) return;

        _updateRunning = true;
        UpdateOverlay.SetDownloading(true);
        string? error = await UpdateChecker.InstallAsync(update);
        _updateRunning = false;
        if (error is not null)
        {
            UpdateOverlay.SetDownloading(false);
            MessageBox.Show(this, error, "Update", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _ws?.Dispose();
        _ws = null;
        Application.Current.Shutdown();
    }

    private void OnToggleUpdateOnStart(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdates = UpdateOnStartMenu.IsChecked;
        _settings.Save();
    }
}
