using System.IO;
using CppSpy.App.Controls;
using CppSpy.Core;
using CppSpy.Core.Explorer;
using CppSpy.Core.Manifest;
using CppSpy.Core.Packages;
using ICSharpCode.AvalonEdit.Highlighting;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private int _packageFileGeneration;

    private async Task OpenPackageFileAsync(PackageFile file, bool preview)
    {
        if (_ws is not { } workspace) return;
        if (file.Name == ManifestXml.ManifestEntry)
        {
            await ShowManifestAsync();
            return;
        }
        string name = Path.GetFileName(file.Name);
        int generation = ++_packageFileGeneration;
        StatusState.Text = $"reading {name}...";
        var text = await Task.Run(() => ReadPackageText(workspace, file));
        if (workspace != _ws || generation != _packageFileGeneration) return;
        if (!text.IsOk)
        {
            StatusState.Text = $"{name}: {text.Error}; right-click to save it";
            return;
        }
        StatusState.Text = $"read {name}";
        OpenDoc($"file:{file.Name}", () =>
        {
            var view = new CodeView
            {
                Syntax = HighlightingManager.Instance.GetDefinitionByExtension(Path.GetExtension(name))?.Name ?? "",
                CodeFontSize = _settings.CodeFontSize,
            };
            view.SetText(text.Value!);
            return (view, name);
        }, preview);
    }

    private static Result<string> ReadPackageText(Workspace workspace, PackageFile file)
    {
        if (file.Length > PackageText.MaxBytes) return Result<string>.Fail($"the file is too large to show ({file.Length:N0} bytes)");
        var data = workspace.ReadPackageFile(file.Name);
        return data.IsOk ? PackageText.Decode(data.Value!) : Result<string>.Fail(data.Error!);
    }

    private async Task SavePackageFileAsync(ExplorerNode node)
    {
        if (_ws is not { } workspace || node.Tag is not PackageFile file) return;
        string name = string.Concat(Path.GetFileName(file.Name).Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Title = "Save file", Filter = "All files (*.*)|*.*", FileName = name };
        if (dialog.ShowDialog(this) != true) return;
        string target = dialog.FileName;
        StatusState.Text = $"saving {name}...";
        var saved = await Task.Run(() => workspace.ExportPackageFile(file.Name, target));
        StatusState.Text = saved.IsOk ? $"saved {PathDisplay.Mask(target)}" : saved.Error!;
    }
}
