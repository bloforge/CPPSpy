using System.IO;
using System.Windows;
using System.Windows.Input;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private const string AllNamespaces = "(all namespaces)";
    private const string GlobalNamespace = "(global namespace)";

    private async Task ExportClassDiagramAsync()
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var namespaces = ClassDiagram.Namespaces(program);
        var choices = new List<string> { AllNamespaces };
        choices.AddRange(namespaces.Select(n => n.Length == 0 ? GlobalNamespace : n));
        var choiceDialog = new ListChoiceDialog("Export class diagram", "namespace to draw:", choices) { Owner = this };
        if (choiceDialog.ShowDialog() != true || choiceDialog.Selected is not { } choice) return;
        string? namespaceName = choice switch
        {
            AllNamespaces => null,
            GlobalNamespace => "",
            _ => choice,
        };
        var invalid = Path.GetInvalidFileNameChars();
        string baseName = namespaceName is { Length: > 0 } ? new string(namespaceName.Select(c => invalid.Contains(c) ? '_' : c).Take(80).ToArray()) : "classes";
        var dialog = new SaveFileDialog
        {
            Title = "Export class diagram",
            Filter = "Mermaid (*.mmd)|*.mmd|Graphviz DOT (*.dot)|*.dot",
            FileName = baseName + "_classes.mmd",
        };
        if (dialog.ShowDialog(this) != true) return;
        string path = dialog.FileName;
        string extension = Path.GetExtension(path);
        bool dot = extension.Equals(".dot", StringComparison.OrdinalIgnoreCase) || (dialog.FilterIndex == 2 && !extension.Equals(".mmd", StringComparison.OrdinalIgnoreCase));
        var cancel = BeginCancellable($"exporting {Path.GetFileName(path)}...");
        string state;
        try
        {
            await Task.Run(() =>
            {
                string text = dot ? ClassDiagram.Dot(program, namespaceName, cancel.Token) : ClassDiagram.Mermaid(program, namespaceName, cancel.Token);
                using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
                writer.Write(text);
            }, cancel.Token);
            state = $"exported {Path.GetFileName(path)}";
        }
        catch (OperationCanceledException)
        {
            state = "class diagram cancelled";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            state = $"failed to export {Path.GetFileName(path)}";
            MessageBox.Show(this, exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        EndCancellable(cancel, state);
        cancel.Dispose();
        CommandManager.InvalidateRequerySuggested();
    }
}
