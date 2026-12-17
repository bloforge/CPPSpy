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
    private async Task ShowManifestAsync()
    {
        if (_ws is null || _ws.ArchivePath is not { } archivePath) return;
        var workspace = _ws;
        SetBusy(true, "reading android manifest...");
        var (xml, summary) = await Task.Run(() => ReadManifest(archivePath));
        if (workspace != _ws) return;
        SetBusy(false, xml.IsOk ? "read AndroidManifest.xml" : xml.Error!);
        if (!xml.IsOk) return;
        string summaryText = summary.IsOk ? summary.Value! : summary.Error!;
        OpenManifestText($"manifest:{archivePath}", $"AndroidManifest.xml ({PathDisplay.Mask(archivePath)})", summaryText, xml.Value!);
    }

    private static (Result<string> Xml, Result<string> Summary) ReadManifest(string archivePath)
    {
        var bytes = ManifestXml.ReadBinary(archivePath);
        if (!bytes.IsOk) return (Result<string>.Fail(bytes.Error!), Result<string>.Fail(bytes.Error!));
        return (ManifestXml.Format(bytes.Value!), ManifestSummary.Describe(bytes.Value!));
    }

    private void SaveManifestXml(string xml)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save android manifest",
            Filter = "XML files (*.xml)|*.xml",
            FileName = ManifestXml.ManifestEntry,
        };
        if (dialog.ShowDialog(this) != true) return;
        string target = dialog.FileName;
        try
        {
            File.WriteAllText(target, xml, new UTF8Encoding(false));
            StatusState.Text = $"saved {PathDisplay.Mask(target)}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            StatusState.Text = $"failed to save {PathDisplay.Mask(target)}: {exception.Message}";
        }
    }

    private void OpenManifestText(string key, string title, string summary, string text)
    {
        OpenDoc(key, () =>
        {
            var summaryView = new TextBox
            {
                Text = summary,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 0, 0, 6),
            };
            var save = new Button
            {
                Content = "Save XML...",
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(8, 2, 8, 2),
            };
            save.Click += (_, _) => SaveManifestXml(text);
            var view = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(summaryView, 0);
            Grid.SetRow(save, 1);
            Grid.SetRow(view, 2);
            grid.Children.Add(summaryView);
            grid.Children.Add(save);
            grid.Children.Add(view);
            return (grid, title);
        }, preview: false);
    }
}
