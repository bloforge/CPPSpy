using System.IO;
using System.Text;
using System.Windows;
using CppSpy.App.Services;
using CppSpy.Core;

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

    private async Task RemoveOldCopiesAfterUpdateAsync()
    {
        var deleted = await OldCopies.DeleteAllAsync();
        if (deleted.Count == 0) return;
        StatusState.Text = $"updated to {UpdateChecker.LocalVersion}; removed {deleted.Count:N0} older {(deleted.Count == 1 ? "copy" : "copies")} of CPPSpy ({string.Join(", ", deleted.Select(c => Path.GetFileName(c.Path)))}), {deleted.Sum(c => c.Size) / 1048576.0:N0} MB";
    }

    private void OfferToRemoveOldCopies()
    {
        var copies = OldCopies.Find();
        if (copies.Count == 0)
        {
            MessageBox.Show(this, "there are no older copies of CPPSpy in this folder", "Older copies", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string folder = Path.GetDirectoryName(copies[0].Path) ?? "";
        var message = new StringBuilder();
        message.AppendLine($"{PathDisplay.Mask(folder)} has {copies.Count:N0} older {(copies.Count == 1 ? "copy" : "copies")} of CPPSpy ({copies.Sum(c => c.Size) / 1048576.0:N0} MB):");
        message.AppendLine();
        foreach (var copy in copies) message.AppendLine($"    {Path.GetFileName(copy.Path)}  ({copy.Version})");
        message.AppendLine();
        message.Append("Move them to the Recycle Bin?");
        if (MessageBox.Show(this, message.ToString(), "Older copies of CPPSpy", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        int moved = OldCopies.Recycle(copies.Select(c => c.Path).ToList());
        StatusState.Text = moved == copies.Count
            ? $"moved {moved:N0} older {(moved == 1 ? "copy" : "copies")} of CPPSpy to the Recycle Bin"
            : $"moved {moved:N0} of {copies.Count:N0} older copies to the Recycle Bin; the others are open or could not be moved";
    }

    private void OnToggleUpdateOnStart(object sender, RoutedEventArgs e) => SetCheckForUpdates(UpdateOnStartMenu.IsChecked);

    internal void SetCheckForUpdates(bool on)
    {
        _settings.CheckForUpdates = on;
        _settings.Save();
        UpdateOnStartMenu.IsChecked = on;
    }
}
