using System.IO;
using System.Windows;
using System.Windows.Controls;
using CppSpy.Core;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.Documents;

public sealed class SceneHierarchyDocument : UserControl, IDocumentView
{
    private readonly SerializedFile _file;
    private readonly string _fileName;
    private readonly Button _export = new() { Content = "export...", Margin = new Thickness(8, 4, 0, 4), Padding = new Thickness(8, 2, 8, 2), IsEnabled = false };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TreeView _tree = new();
    private IReadOnlyList<HierarchyNode> _roots = [];

    public SceneHierarchyDocument(string fileName, SerializedFile file)
    {
        _file = file;
        _fileName = fileName;
        Title = $"hierarchy: {fileName}";
        Key = $"hierarchy:{fileName}";
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(_export);
        top.Children.Add(_status);
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(_tree);
        Content = layout;
        _status.Text = "reading hierarchy...";
        _export.Click += async (_, _) => await ExportAsync();
        _ = LoadAsync();
    }

    public string Key { get; }

    public string Title { get; }

    public void RefreshContent() { }

    private async Task LoadAsync()
    {
        var file = _file;
        var roots = await Task.Run(() => SceneHierarchy.Build(file));
        _roots = roots;
        foreach (var root in roots) _tree.Items.Add(CreateItem(root));
        _status.Text = roots.Count == 0 ? "no transforms in this file" : $"{roots.Count:N0} root object(s)";
        _export.IsEnabled = roots.Count > 0;
    }

    private async Task ExportAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export hierarchy",
            Filter = "Text files|*.txt|All files (*.*)|*.*",
            FileName = $"{Path.GetFileNameWithoutExtension(_fileName)}.hierarchy.txt",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string path = dialog.FileName;
        var roots = _roots;
        _status.Text = "exporting hierarchy...";
        var result = await Task.Run(() => WriteText(path, SceneHierarchy.ToText(roots)));
        _status.Text = result.IsOk ? $"exported hierarchy to {PathDisplay.Mask(path)}" : result.Error!;
    }

    private static Result<bool> WriteText(string path, string text)
    {
        try
        {
            using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
            writer.Write(text);
            return Result<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to export hierarchy: {exception.Message}");
        }
    }

    private static TreeViewItem CreateItem(HierarchyNode node)
    {
        var item = new TreeViewItem { Header = node.Name, Tag = node };
        if (node.Children.Count == 0) return item;
        item.Items.Add(new TreeViewItem());
        item.Expanded += ExpandChildren;
        return item;
    }

    private static void ExpandChildren(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem item || item.Tag is not HierarchyNode node) return;
        item.Tag = null;
        item.Items.Clear();
        foreach (var child in node.Children) item.Items.Add(CreateItem(child));
    }
}
