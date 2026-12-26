using System.IO;
using System.Windows;
using System.Windows.Controls;
using CppSpy.Core;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using Microsoft.Win32;

namespace CppSpy.App.Documents;

public sealed class SceneHierarchyDocument : UserControl, IDocumentView
{
    private readonly SerializedFile _file;
    private readonly string _fileName;
    private readonly Button _export = new() { Content = "export...", Margin = new Thickness(8, 4, 0, 4), Padding = new Thickness(8, 2, 8, 2), IsEnabled = false };
    private readonly TextBox _search = new() { Width = 220, Margin = new Thickness(8, 4, 0, 4), Padding = new Thickness(4, 2, 4, 2) };
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4, 8, 4), VerticalAlignment = VerticalAlignment.Center };
    private readonly TreeView _tree = new();
    private readonly TextBlock _inspectorTitle = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _inspectorText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
    private readonly StackPanel _sections = new();
    private readonly Func<Il2CppProgram?> _program;
    private readonly AssetCatalog? _catalog;
    private readonly Action<AssetRow> _openFile;
    private readonly TextBlock _componentsTitle = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 2) };
    private readonly ListBox _components = new() { MinHeight = 40, MaxHeight = 220 };
    private readonly TextBlock _referrersTitle = new() { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 2) };
    private readonly ListBox _referrers = new() { MinHeight = 40, MaxHeight = 220 };
    private readonly Dictionary<long, TreeViewItem> _items = [];
    private IReadOnlyList<HierarchyNode> _roots = [];
    private int _inspectGeneration;
    private int _searchGeneration;
    private bool _filtering;

    public SceneHierarchyDocument(string fileName, SerializedFile file, Func<Il2CppProgram?> program, AssetCatalog? catalog, Action<AssetRow> openFile)
    {
        _file = file;
        _program = program;
        _catalog = catalog;
        _openFile = openFile;
        _fileName = fileName;
        Title = $"hierarchy: {fileName}";
        Key = $"hierarchy:{fileName}";
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        top.Children.Add(_export);
        top.Children.Add(_search);
        top.Children.Add(_status);
        var inspector = new StackPanel { Margin = new Thickness(8) };
        inspector.Children.Add(_inspectorTitle);
        inspector.Children.Add(_inspectorText);
        inspector.Children.Add(_componentsTitle);
        inspector.Children.Add(_components);
        inspector.Children.Add(_referrersTitle);
        inspector.Children.Add(_referrers);
        inspector.Children.Add(_sections);
        var side = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = inspector };
        var body = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }, new ColumnDefinition { Width = new GridLength(360) } } };
        Grid.SetColumn(side, 1);
        body.Children.Add(_tree);
        body.Children.Add(side);
        var layout = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        layout.Children.Add(body);
        Content = layout;
        _status.Text = "reading hierarchy...";
        ClearInspector();
        _export.Click += async (_, _) => await ExportAsync();
        _tree.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        VirtualizingPanel.SetIsVirtualizing(_tree, true);
        VirtualizingPanel.SetVirtualizationMode(_tree, VirtualizationMode.Recycling);
        _search.TextChanged += async (_, _) => await FilterAsync();
        _tree.SelectedItemChanged += (_, e) => SelectedChanged(e.NewValue);
        _components.MouseDoubleClick += (_, _) => JumpTo(_components.SelectedItem);
        _referrers.MouseDoubleClick += (_, _) => JumpTo(_referrers.SelectedItem);
        _components.KeyDown += OnListKeyDown;
        _referrers.KeyDown += OnListKeyDown;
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
        ShowRoots(roots);
        _status.Text = roots.Count == 0 ? "no transforms in this file" : $"{roots.Count:N0} root object(s)";
        _export.IsEnabled = roots.Count > 0;
    }

    private void ShowRoots(IReadOnlyList<HierarchyNode> roots)
    {
        _items.Clear();
        _tree.Items.Clear();
        foreach (var root in roots) _tree.Items.Add(CreateItem(root));
    }

    private async Task FilterAsync()
    {
        int generation = ++_searchGeneration;
        string query = _search.Text;
        var roots = _roots;
        var shown = await Task.Run(() => HierarchyFilter.Prune(roots, query));
        if (generation != _searchGeneration) return;
        _filtering = !string.IsNullOrWhiteSpace(query);
        ShowRoots(shown);
        if (_filtering) foreach (var root in _tree.Items.OfType<TreeViewItem>()) root.IsExpanded = true;
        _status.Text = _filtering ? $"{shown.Count:N0} matching root object(s)" : $"{roots.Count:N0} root object(s)";
    }

    private void SelectedChanged(object? newValue)
    {
        if (newValue is not TreeViewItem { Tag: HierarchyNode node }) return;
        _ = InspectAsync(node.PathId);
    }

    private async Task InspectAsync(long pathId)
    {
        int generation = ++_inspectGeneration;
        var file = _file;
        _inspectorTitle.Text = "reading object...";
        string fileName = _fileName;
        var program = _program();
        var catalog = _catalog;
        var result = await Task.Run(() => SceneInspector.Describe(file, fileName, pathId, program, pointer => PointerTargets.Find(catalog, file, fileName, pointer)));
        if (generation != _inspectGeneration) return;
        if (!result.IsOk)
        {
            ClearInspector();
            _inspectorTitle.Text = result.Error!;
            return;
        }
        ShowInspected(result.Value!);
    }

    private void ShowInspected(InspectedGameObject inspected)
    {
        var info = inspected.Info;
        _inspectorTitle.Text = info.Name.Length == 0 ? $"object {inspected.PathId}" : info.Name;
        var lines = new List<string>
        {
            $"game object [{inspected.PathId}], layer {info.Layer}, tag {info.Tag}, {(info.IsActive ? "active" : "inactive")}",
        };
        if (inspected.Transform is { } transform)
        {
            var p = transform.Position;
            var r = transform.Rotation;
            var s = transform.Scale;
            lines.Add($"position {p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}");
            lines.Add($"rotation {r.X:0.###}, {r.Y:0.###}, {r.Z:0.###}, {r.W:0.###}");
            lines.Add($"scale {s.X:0.###}, {s.Y:0.###}, {s.Z:0.###}");
            lines.Add($"children {transform.ChildCount:N0}" + (transform.ParentPathId == 0 ? ", root" : $", parent [{transform.ParentPathId}]"));
        }
        _inspectorText.Text = string.Join("\n", lines);
        _componentsTitle.Text = $"components ({inspected.Components.Count:N0})";
        _referrersTitle.Text = $"referenced by ({inspected.ReferencedBy.Count:N0})";
        FillList(_components, inspected.Components);
        FillList(_referrers, inspected.ReferencedBy);
        FillSections(inspected.Sections);
    }

    private static void FillList(ListBox list, IReadOnlyList<InspectedObjectRef> references)
    {
        list.Items.Clear();
        foreach (var reference in references)
        {
            string name = reference.Name.Length == 0 ? string.Empty : $"  {reference.Name}";
            list.Items.Add(new ListBoxItem { Content = $"{reference.Label}{name} [{reference.PathId}]", Tag = reference });
        }
    }

    private void ClearInspector()
    {
        _inspectorTitle.Text = "select an object";
        _inspectorText.Text = string.Empty;
        _componentsTitle.Text = "components";
        _referrersTitle.Text = "referenced by";
        _components.Items.Clear();
        _referrers.Items.Clear();
        _sections.Children.Clear();
    }

    private void FillSections(IReadOnlyList<ComponentSection> sections)
    {
        _sections.Children.Clear();
        foreach (var section in sections)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = string.Join("\n", section.Lines), TextWrapping = TextWrapping.Wrap, FontFamily = new System.Windows.Media.FontFamily("Consolas") });
            foreach (var target in section.References.Where(target => target.TypeName is "Transform" or "RectTransform" or "GameObject")) content.Children.Add(OpenButton(target));
            _sections.Children.Add(new Expander { Header = section.Title, Content = content, Margin = new Thickness(0, 4, 0, 0) });
        }
    }

    private Button OpenButton(AssetRow target)
    {
        var button = new Button { Content = $"open {target.File} tree", Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        button.Click += (_, _) => _openFile(target);
        return button;
    }

    private void OnListKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter || sender is not ListBox list) return;
        JumpTo(list.SelectedItem);
        e.Handled = true;
    }

    private void JumpTo(object? selected)
    {
        if (selected is not ListBoxItem { Tag: InspectedObjectRef reference }) return;
        if (_filtering)
        {
            _status.Text = "clear the search to open this object in the tree";
            return;
        }
        var path = HierarchyFilter.PathTo(_roots, reference.PathId);
        if (path.Count == 0)
        {
            _status.Text = $"{reference.Label} [{reference.PathId}] is not in the hierarchy";
            return;
        }
        for (int i = 0; i < path.Count - 1; i++)
        {
            if (_items.TryGetValue(path[i], out var ancestor)) ancestor.IsExpanded = true;
        }
        if (!_items.TryGetValue(reference.PathId, out var target)) return;
        target.IsSelected = true;
        target.BringIntoView();
    }

    private async Task ExportAsync()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export hierarchy",
            Filter = "Text files|*.txt|JSON with components|*.json|All files (*.*)|*.*",
            FileName = $"{Path.GetFileNameWithoutExtension(_fileName)}.hierarchy.txt",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string path = dialog.FileName;
        var roots = _roots;
        bool json = dialog.FilterIndex == 2 || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        var file = _file;
        string fileName = _fileName;
        var program = _program();
        _status.Text = "exporting hierarchy...";
        var result = await Task.Run(() => json ? WriteJson(path, file, fileName, program) : WriteText(path, SceneHierarchy.ToText(roots)));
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

    private static Result<bool> WriteJson(string path, SerializedFile file, string fileName, Il2CppProgram? program)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            var written = SceneJson.Write(file, fileName, program, stream);
            return written.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(written.Error!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to export hierarchy: {exception.Message}");
        }
    }

    private TreeViewItem CreateItem(HierarchyNode node)
    {
        var item = new TreeViewItem { Header = node.Name, Tag = node };
        _items[node.PathId] = item;
        if (node.Children.Count == 0) return item;
        item.Items.Add(new TreeViewItem());
        item.Expanded += ExpandChildren;
        return item;
    }

    private void ExpandChildren(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem item || item.Tag is not HierarchyNode node) return;
        if (item.Items.Count != 1 || item.Items[0] is not TreeViewItem { Tag: null }) return;
        item.Items.Clear();
        foreach (var child in node.Children)
        {
            var childItem = CreateItem(child);
            item.Items.Add(childItem);
            if (_filtering) childItem.IsExpanded = true;
        }
    }
}
