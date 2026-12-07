using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Manifest;
using Microsoft.Win32;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportManifestAsync()
    {
        if (_ws is null || _ws.ArchivePath is not { } archivePath) return;
        var workspace = _ws;
        var dialog = new SaveFileDialog
        {
            Title = "Export android manifest",
            Filter = "XML files (*.xml)|*.xml",
            FileName = ManifestXml.ManifestEntry,
        };
        if (dialog.ShowDialog(this) != true) return;
        string target = dialog.FileName;
        SetBusy(true, "exporting AndroidManifest.xml...");
        var xml = await Task.Run(() => ManifestXml.FromArchive(archivePath));
        if (workspace != _ws) return;
        if (!xml.IsOk)
        {
            SetBusy(false, xml.Error!);
            return;
        }
        try
        {
            await File.WriteAllTextAsync(target, xml.Value!, new UTF8Encoding(false));
            SetBusy(false, $"exported {PathDisplay.Mask(target)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetBusy(false, $"failed to export {PathDisplay.Mask(target)}: {exception.Message}");
        }
    }

    private async Task ShowManifestAsync()
    {
        if (_ws is null || _ws.ArchivePath is not { } archivePath) return;
        var workspace = _ws;
        SetBusy(true, "reading android manifest...");
        var xml = await Task.Run(() => ManifestXml.FromArchive(archivePath));
        if (workspace != _ws) return;
        SetBusy(false, xml.IsOk ? "read AndroidManifest.xml" : xml.Error!);
        if (!xml.IsOk) return;
        OpenDoc($"manifest:{archivePath}", () =>
        {
            var view = new TextBox
            {
                Text = xml.Value!,
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            return (view, $"AndroidManifest.xml ({PathDisplay.Mask(archivePath)})");
        }, preview: false);
    }
}
