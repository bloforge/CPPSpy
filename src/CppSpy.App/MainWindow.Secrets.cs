using System.IO;
using System.Text;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportSecretsReportAsync()
    {
        if (_ws?.Image is not { } image) return;
        var dialog = new SaveFileDialog { Title = "Export secrets report", Filter = "Text (*.txt)|*.txt|All files (*.*)|*.*", FileName = "secrets-report.txt" };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        SetBusy(true, "exporting secrets report...");
        try
        {
            string text = await Task.Run(() => SecretReport.Create(image, SecretScanner.Scan(image)));
            await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));
            SetBusy(false, $"exported secrets report to {PathDisplay.Mask(path)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, $"failed to export secrets report to {PathDisplay.Mask(path)}");
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
