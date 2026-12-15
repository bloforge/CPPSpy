using System.IO;
using System.Windows;
using System.Windows.Input;
using CppSpy.Core;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportCSharpProjectAsync()
    {
        if (_ws?.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) return;
        var typeDefs = ExplorerBuilder.AllScriptTypeDefs(program);
        if (typeDefs.Count == 0) return;
        var dialog = new OpenFolderDialog { Title = "Choose a folder for the C# project" };
        if (dialog.ShowDialog(this) != true) return;
        string folder = dialog.FolderName;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, "exporting c# project...");
        var progress = new Progress<string>(status => { if (_irDumpCancel == cancel) StatusState.Text = status; });
        try
        {
            var result = await Task.Run(() => CSharpProjectExporter.Export(program, decompiler, typeDefs, folder, includeBodies: true, progress, cancel.Token), cancel.Token);
            if (!result.IsOk)
            {
                SetBusy(false, $"failed to export c# project to {PathDisplay.Mask(folder)}");
                MessageBox.Show(this, result.Error, "Cannot export C# project", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var export = result.Value!;
            string errors = export.Errors.Count > 0 ? $", {export.Errors.Count:N0} error(s)" : "";
            SetBusy(false, $"exported c# project to {PathDisplay.Mask(export.SolutionPath)} ({export.ProjectCount:N0} projects, {export.Count:N0} files{errors})");
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "c# project export cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            SetBusy(false, $"failed to export c# project to {PathDisplay.Mask(folder)}");
            MessageBox.Show(this, exception.Message, "Cannot write C# project", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
