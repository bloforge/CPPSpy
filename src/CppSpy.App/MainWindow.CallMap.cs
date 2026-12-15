using System.IO;
using System.Windows;
using System.Windows.Input;
using CppSpy.Core.Analysis;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportCallMapAsync()
    {
        if (_ws?.Image is not { } image) return;
        var dialog = new SaveFileDialog { Title = "Export call map", Filter = "JSON (*.json)|*.json|All files (*.*)|*.*", FileName = "call-map.json" };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        var cancel = BeginCancellable($"exporting {Path.GetFileName(path)}...");
        try
        {
            string text = await Task.Run(() => CallMapJson.Build(image, cancel.Token), cancel.Token);
            await File.WriteAllTextAsync(path, text, new System.Text.UTF8Encoding(false));
            EndCancellable(cancel, $"exported {Path.GetFileName(path)}");
        }
        catch (OperationCanceledException)
        {
            EndCancellable(cancel, "call map cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            EndCancellable(cancel, $"failed to export {Path.GetFileName(path)}");
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            cancel.Dispose();
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
