using System.IO;
using System.Windows;
using System.Windows.Input;
using CppSpy.Core;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportHtmlDumpAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the html dump" };
        if (dialog.ShowDialog(this) != true) return;
        string folder = dialog.FolderName;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, "exporting html dump...");
        var progress = new Progress<string>(status => { if (_irDumpCancel == cancel) StatusState.Text = status; });
        try
        {
            await Task.Run(() => HtmlDumpExporter.Write(program, folder, progress, cancel.Token), cancel.Token);
            SetBusy(false, $"exported html dump to {PathDisplay.Mask(folder)}");
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "html dump export cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, "failed to export html dump");
            MessageBox.Show(this, exception.Message, "Cannot write html dump", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
