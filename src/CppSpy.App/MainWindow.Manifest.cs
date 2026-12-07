using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Manifest;

namespace CppSpy.App;

public partial class MainWindow
{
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
