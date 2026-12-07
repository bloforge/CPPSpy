using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class SceneHierarchyDocument : UserControl, IDocumentView
{
    private readonly SerializedFile _file;
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4) };
    private readonly TreeView _tree = new();

    public SceneHierarchyDocument(string fileName, SerializedFile file)
    {
        _file = file;
        Title = $"hierarchy: {fileName}";
        Key = $"hierarchy:{fileName}";
        var layout = new DockPanel();
        DockPanel.SetDock(_status, Dock.Top);
        layout.Children.Add(_status);
        layout.Children.Add(_tree);
        Content = layout;
        _status.Text = "reading hierarchy...";
        _ = LoadAsync();
    }

    public string Key { get; }

    public string Title { get; }

    public void RefreshContent() { }

    private async Task LoadAsync()
    {
        var file = _file;
        var roots = await Task.Run(() => SceneHierarchy.Build(file));
        foreach (var root in roots) _tree.Items.Add(CreateItem(root));
        _status.Text = roots.Count == 0 ? "no transforms in this file" : $"{roots.Count:N0} root object(s)";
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
