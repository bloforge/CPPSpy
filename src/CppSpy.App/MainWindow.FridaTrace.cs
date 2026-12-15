using System.IO;
using System.Windows;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private string _lastTracePattern = "";

    private async Task ExportFridaTraceAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var workspace = _ws;
        string? text = InputDialog.Ask(this, "Export Frida trace script", "Class or namespace:", _lastTracePattern,
            "* matches any text and ? one character, and case is ignored. Type Game.Player for one class or Game for a namespace.",
            validate: input => NamePattern.Parse(input) is { IsOk: false } bad ? bad.Error : null);
        if (text is null || NamePattern.Parse(text) is not { IsOk: true } parsed) return;
        _lastTracePattern = text.Trim();
        var pattern = parsed.Value!;
        StatusState.Text = $"finding methods in {_lastTracePattern}...";
        var methods = await Task.Run(() => FridaTraceScript.Select(program, pattern));
        if (workspace != _ws) return;
        if (methods.Count == 0) { StatusState.Text = $"no methods with code in {_lastTracePattern}"; return; }
        string capped = methods.Count > FridaTraceScript.HookLimit ? $" Only the first {FridaTraceScript.HookLimit} are hooked." : "";
        if (MessageBox.Show(this, $"{methods.Count} method(s) with code match {_lastTracePattern}.{capped}\n\nEach one logs its arguments on entry and its return value on leave.", "Export Frida trace script", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) { StatusState.Text = ""; return; }

        var dialog = new SaveFileDialog { Title = "Export Frida trace script", Filter = "JavaScript (*.js)|*.js|All files (*.*)|*.*", FileName = "trace.js" };
        if (dialog.ShowDialog(this) != true) { StatusState.Text = ""; return; }
        string path = dialog.FileName;
        var cancel = BeginCancellable("exporting frida trace script...");
        try
        {
            string script = await Task.Run(() => FridaTraceScript.Build(program, methods, cancel.Token), cancel.Token);
            await using (var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false)))
                await writer.WriteAsync(script);
            EndCancellable(cancel, $"exported frida trace script to {PathDisplay.Mask(path)}");
        }
        catch (OperationCanceledException)
        {
            EndCancellable(cancel, "frida trace script export cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            EndCancellable(cancel, $"failed to export frida trace script to {PathDisplay.Mask(path)}");
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            cancel.Dispose();
        }
    }
}
