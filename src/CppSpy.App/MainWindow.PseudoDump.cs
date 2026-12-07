using System.IO;
using System.Windows;
using System.Windows.Input;
using CppSpy.Core;
using CppSpy.Core.Decompiler;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportPseudoCAsync()
    {
        if (_ws is null) return;
        var image = _ws.Image;
        var functions = PseudoCDump.Targets(image);
        string question = $"this decompiles {functions.Count:N0} functions and can take a long time;\ncontinue?";
        if (MessageBox.Show(this, question, "Export Pseudo C", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var dialog = new SaveFileDialog { Title = "Export Pseudo C", Filter = "C (*.c)|*.c|Text (*.txt)|*.txt|All files (*.*)|*.*", FileName = "pseudo-c.c" };
        if (dialog.ShowDialog(this) != true) return;

        string path = dialog.FileName;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, $"decompiling functions: 0 of {functions.Count:N0}");
        var progress = new Progress<string>(status => { if (_irDumpCancel == cancel) StatusState.Text = status; });
        try
        {
            await Task.Run(() => WritePseudoC(image, functions, path, progress, cancel.Token), cancel.Token);
            SetBusy(false, $"pseudo C saved to {PathDisplay.Mask(path)}");
        }
        catch (OperationCanceledException)
        {
            DeletePartial(path);
            SetBusy(false, "pseudo C cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, $"failed to write {PathDisplay.Mask(path)}: {exception.Message}");
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static void WritePseudoC(BinaryImage image, List<Function> functions, string path, IProgress<string> progress, CancellationToken cancellationToken)
    {
        using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
        PseudoCDump.Write(image, functions, writer, progress, cancellationToken);
    }
}
