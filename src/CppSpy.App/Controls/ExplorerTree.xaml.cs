using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.App.ViewModels;
using CppSpy.Core;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Packages;

namespace CppSpy.App.Controls;

public partial class ExplorerTree : UserControl
{
    private readonly ObservableCollection<ExplorerNodeVm> _roots = new();
    private readonly List<ExplorerNodeVm> _multi = new();
    private ExplorerNodeVm? _anchor;
    private bool _quiet;
    private ExplorerNodeVm? _menuNode;
    private bool _menuFromMouse;

    public ExplorerTree()
    {
        InitializeComponent();
        Tree.ItemsSource = _roots;
    }

    public event Action<ExplorerNode, bool>? NodeActivated;

    public event Action<IReadOnlyList<ExplorerNode>>? ExportScriptsRequested;
    public event Action<ExplorerNode>? FindUsagesRequested;
    public event Action<ExplorerNode>? HierarchyRequested;
    public event Action<ExplorerNode>? FindAssetsRequested;
    public event Action<ExplorerNode, HookAction>? HookRequested;
    public event Action<ExplorerNode>? RemoveHookRequested;
    public event Action<ExplorerNode>? ToggleHookRequested;
    public event Action<ExplorerNode>? RevertPatchRequested;
    public event Action<ExplorerNode>? SaveFileRequested;
    public event Action<ExplorerNode>? NoteRequested;
    public event Action<ExplorerNode>? CSharpHookRequested;
    public event Action<ExplorerNode>? ScriptEditRequested;
    public event Action<ExplorerNode>? ScriptDeleteRequested;

    public string EmptyMessage { get; set; } = "nothing to show";

    public Il2CppProgram? Program { get; set; }

    public void SetRoots(IEnumerable<ExplorerNode> roots, string? emptyMessage = null)
    {
        _quiet = true;
        try
        {
            _roots.Clear();
            foreach (var root in roots) _roots.Add(new ExplorerNodeVm(root));
        }
        finally { _quiet = false; }
        _multi.Clear();
        _anchor = null;
        EmptyText.Text = emptyMessage ?? EmptyMessage;
        EmptyText.Visibility = _roots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Clear() => SetRoots(Array.Empty<ExplorerNode>());

    public void FocusSelection()
    {
        if ((Current ?? _roots.FirstOrDefault()) is not { } target) { Tree.Focus(); return; }
        target.IsSelected = true;
        FocusItem(target);
    }

    public void OpenFirst()
    {
        if (_roots.FirstOrDefault() is not { } target) return;
        target.IsSelected = true;
        FocusItem(target);
        if (target.Model is { Tag: not null } model) NodeActivated?.Invoke(model, false);
    }

    private void FocusItem(ExplorerNodeVm target)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (ContainerFor(Tree, target) is not { } item) { Tree.Focus(); return; }
            item.BringIntoView();
            item.Focus();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private ExplorerNodeVm? Current => Tree.SelectedItem as ExplorerNodeVm;

    public ExplorerNode? SelectedNode => Current?.Model;

    private static object? TagOf(ExplorerNodeVm? node) => node?.Model?.Tag;

    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_quiet || e.NewValue is not ExplorerNodeVm { Model: { } model } viewModel) return;
        if (_multi.Count == 0) _anchor = viewModel;
        if (model.HasChildren && model.Tag is null) return;
        NodeActivated?.Invoke(model, true);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dependencyObject && FindItem(dependencyObject) is { DataContext: ExplorerNodeVm { Model: { } model } } && model.Tag is not null)
            NodeActivated?.Invoke(model, false);
    }

    private static TreeViewItem? FindItem(DependencyObject dependencyObject)
    {
        while (dependencyObject is not null and not TreeViewItem) dependencyObject = System.Windows.Media.VisualTreeHelper.GetParent(dependencyObject);
        return dependencyObject as TreeViewItem;
    }

    private static bool OnExpander(DependencyObject dependencyObject)
    {
        while (dependencyObject is not null and not TreeViewItem)
        {
            if (dependencyObject is System.Windows.Controls.Primitives.ToggleButton) return true;
            dependencyObject = System.Windows.Media.VisualTreeHelper.GetParent(dependencyObject);
        }
        return false;
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject dependencyObject || FindItem(dependencyObject) is not { DataContext: ExplorerNodeVm viewModel }) return;
        if (OnExpander(dependencyObject)) return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Shift) && _anchor is not null)
        {
            var flatNodes = Flatten();
            int anchorIndex = flatNodes.IndexOf(_anchor), clickedIndex = flatNodes.IndexOf(viewModel);
            if (anchorIndex < 0 || clickedIndex < 0) return;
            SelectRange(flatNodes, anchorIndex, clickedIndex);
            e.Handled = true;
        }
        else if (modifiers.HasFlag(ModifierKeys.Control))
        {
            if (viewModel.IsMultiSelected) { viewModel.IsMultiSelected = false; _multi.Remove(viewModel); }
            else { viewModel.IsMultiSelected = true; _multi.Add(viewModel); }
            _anchor = viewModel;
            e.Handled = true;
        }
        else
        {
            ClearMulti();
            _anchor = viewModel;
        }
    }

    private void OnPreviewMouseRightDown(object sender, MouseButtonEventArgs e)
    {
        _menuNode = e.OriginalSource is DependencyObject dependencyObject && FindItem(dependencyObject) is { DataContext: ExplorerNodeVm viewModel } ? viewModel : null;
        _menuFromMouse = true;
    }

    private void SelectRange(List<ExplorerNodeVm> flatNodes, int from, int to)
    {
        ClearMulti();
        foreach (var node in flatNodes.Skip(Math.Min(from, to)).Take(Math.Abs(to - from) + 1))
        {
            node.IsMultiSelected = true;
            _multi.Add(node);
        }
    }

    private void ClearMulti()
    {
        foreach (var node in _multi) node.IsMultiSelected = false;
        _multi.Clear();
    }

    private List<ExplorerNodeVm> Flatten()
    {
        var list = new List<ExplorerNodeVm>();
        void Walk(ExplorerNodeVm node)
        {
            list.Add(node);
            if (node.IsExpanded) foreach (var child in node.Children) Walk(child);
        }
        foreach (var root in _roots) Walk(root);
        return list;
    }

    private List<ExplorerNode> SelectedTypeNodes()
    {
        IEnumerable<ExplorerNodeVm> selected = _multi.Count > 0 ? _multi : _menuNode is { } current ? new[] { current } : Array.Empty<ExplorerNodeVm>();
        var nodes = new List<ExplorerNode>();
        foreach (var viewModel in selected)
            if (viewModel.Model is { Tag: ScriptTag or TypeTag } model) nodes.Add(model);
        return nodes;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _multi.Count > 0) { ClearMulti(); e.Handled = true; return; }
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { CopyNames(Current); e.Handled = true; return; }
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { SelectAllVisible(); e.Handled = true; return; }
        if (e.Key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Shift) { ExtendSelection(e.Key == Key.Down ? 1 : -1); e.Handled = true; return; }
        if (e.Key != Key.Enter || Current is not { Model: { } model }) return;
        if (model.Tag is not null) NodeActivated?.Invoke(model, false);
        else Current.IsExpanded = !Current.IsExpanded;
        e.Handled = true;
    }

    private void SelectAllVisible()
    {
        var flatNodes = Flatten();
        if (flatNodes.Count > 0) SelectRange(flatNodes, 0, flatNodes.Count - 1);
    }

    private void ExtendSelection(int step)
    {
        if (Current is not { } current) return;
        var flatNodes = Flatten();
        int index = flatNodes.IndexOf(current), next = index + step;
        if (index < 0 || next < 0 || next >= flatNodes.Count) return;
        int anchorIndex = _anchor is null ? -1 : flatNodes.IndexOf(_anchor);
        if (anchorIndex < 0) { _anchor = current; anchorIndex = index; }
        SelectRange(flatNodes, anchorIndex, next);
        var target = flatNodes[next];
        _quiet = true;
        try { target.IsSelected = true; }
        finally { _quiet = false; }
        FocusItem(target);
    }

    private static TreeViewItem? ContainerFor(DependencyObject parent, ExplorerNodeVm node)
    {
        int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is TreeViewItem { DataContext: var context } item && ReferenceEquals(context, node)) return item;
            if (ContainerFor(child, node) is { } found) return found;
        }
        return null;
    }

    private void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        if (!_menuFromMouse) _menuNode = Current;
        _menuFromMouse = false;
        var types = SelectedTypeNodes();
        var visibility = types.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportSelectedItem.Visibility = visibility;
        ExportSeparator.Visibility = visibility;
        if (types.Count > 0) ExportSelectedItem.Header = types.Count == 1 ? "Export As..." : $"Export {types.Count} As...";
        var tag = TagOf(_menuNode);
        CopyAddressItem.Visibility = AddressNodes().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        bool managedMethod = tag is MethodTag or Function { Il2CppMethod: >= 0 };
        FindUsagesItem.Visibility = tag is MethodTag or FieldTag or TypeTag or ScriptTag or LiteralTag or PropertyTag or EventTag ? Visibility.Visible : Visibility.Collapsed;
        HierarchyItem.Visibility = tag is MethodTag or TypeTag or ScriptTag ? Visibility.Visible : Visibility.Collapsed;
        FindAssetsItem.Visibility = tag is TypeTag or ScriptTag or LiteralTag ? Visibility.Visible : Visibility.Collapsed;
        NoteItem.Visibility = tag is TypeTag or ScriptTag or MethodTag or FieldTag or PropertyTag ? Visibility.Visible : Visibility.Collapsed;
        HookItem.Visibility = managedMethod || tag is PropertyTag or FieldTag or ScriptTag or TypeTag or LiteralTag ? Visibility.Visible : Visibility.Collapsed;
        HookReturnItem.Visibility = managedMethod ? Visibility.Visible : Visibility.Collapsed;
        HookCSharpItem.Visibility = HookReturnItem.Visibility;
        HookCustomItem.Visibility = HookReturnItem.Visibility;
        HookScaleItem.Visibility = HookReturnItem.Visibility;
        HookArgumentItem.Visibility = HookReturnItem.Visibility;
        HookEditItem.Visibility = HookReturnItem.Visibility;
        HookCallsItem.Visibility = HookReturnItem.Visibility;
        HookLockItem.Visibility = tag is PropertyTag or FieldTag ? Visibility.Visible : Visibility.Collapsed;
        HookDisableItem.Visibility = tag is ScriptTag or TypeTag ? Visibility.Visible : Visibility.Collapsed;
        HookCallbacksItem.Visibility = HookDisableItem.Visibility;
        HookReplaceItem.Visibility = tag is LiteralTag ? Visibility.Visible : Visibility.Collapsed;
        RemoveHookItem.Visibility = tag is HookTag ? Visibility.Visible : Visibility.Collapsed;
        ToggleHookItem.Visibility = RemoveHookItem.Visibility;
        ToggleHookItem.Header = tag is HookTag { Disabled: true } ? "Turn hook on" : "Turn hook off";
        RevertPatchItem.Visibility = tag is Patch ? Visibility.Visible : Visibility.Collapsed;
        SaveFileItem.Visibility = tag is PackageFile ? Visibility.Visible : Visibility.Collapsed;
        EditScriptItem.Visibility = tag is TypeTag or ScriptTag ? Visibility.Visible : Visibility.Collapsed;
        DeleteScriptItem.Visibility = EditScriptItem.Visibility;
    }

    private void OnMenuHook(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model } && sender is MenuItem { Tag: string name } && Enum.TryParse<HookAction>(name, out var action))
            HookRequested?.Invoke(model, action);
    }

    private void OnMenuHookCSharp(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model }) CSharpHookRequested?.Invoke(model);
    }

    private void OnMenuEditScript(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: TypeTag or ScriptTag } model }) ScriptEditRequested?.Invoke(model);
    }

    private void OnMenuDeleteScript(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: TypeTag or ScriptTag } model }) ScriptDeleteRequested?.Invoke(model);
    }

    private void OnMenuToggleHook(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: HookTag } model }) ToggleHookRequested?.Invoke(model);
    }

    private void OnMenuRemoveHook(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: HookTag } model }) RemoveHookRequested?.Invoke(model);
    }

    private void OnMenuRevertPatch(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: Patch } model }) RevertPatchRequested?.Invoke(model);
    }

    private void OnMenuFindAssets(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model }) FindAssetsRequested?.Invoke(model);
    }

    private void OnMenuSaveFile(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: PackageFile } model }) SaveFileRequested?.Invoke(model);
    }

    private void OnMenuNote(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model }) NoteRequested?.Invoke(model);
    }

    private void OnMenuHierarchy(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model }) HierarchyRequested?.Invoke(model);
    }

    private void OnMenuFindUsages(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model }) FindUsagesRequested?.Invoke(model);
    }

    private void OnMenuExportSelected(object sender, RoutedEventArgs e)
    {
        var types = SelectedTypeNodes();
        if (types.Count > 0) ExportScriptsRequested?.Invoke(types);
    }

    private void OnMenuOpen(object sender, RoutedEventArgs e)
    {
        if (_menuNode is { Model: { Tag: not null } model }) NodeActivated?.Invoke(model, false);
    }

    private void OnMenuCopyName(object sender, RoutedEventArgs e)
    {
        CopyNames(_menuNode);
    }

    private void OnMenuCopyAddress(object sender, RoutedEventArgs e)
    {
        var addresses = AddressNodes();
        if (addresses.Count > 0) CopyText(string.Join(Environment.NewLine, addresses));
    }

    private List<string> AddressNodes()
    {
        var nodes = _multi.Count > 0 ? _multi : _menuNode is { } node ? new List<ExplorerNodeVm> { node } : new List<ExplorerNodeVm>();
        return nodes.Select(viewModel => viewModel.Model is { } model ? AddressOf(model) : null).OfType<string>().ToList();
    }

    private string? AddressOf(ExplorerNode model) => NodeAddress.Of(model.Tag, Program) is { } address ? "0x" + address.ToString("X") : null;

    private void OnMenuExpand(object sender, RoutedEventArgs e)
    {
        if (_menuNode is not { } node) return;
        foreach (var child in node.Children.Take(500)) child.IsExpanded = true;
        node.IsExpanded = true;
    }

    private void OnMenuCollapseAll(object sender, RoutedEventArgs e)
    {
        foreach (var root in _roots) Collapse(root);
    }

    private static void Collapse(ExplorerNodeVm node)
    {
        if (!node.IsExpanded) return;
        foreach (var child in node.Children) Collapse(child);
        node.IsExpanded = false;
    }

    private void CopyNames(ExplorerNodeVm? fallback)
    {
        if (_multi.Count > 0) CopyText(string.Join(Environment.NewLine, _multi.Select(node => node.Title)));
        else if (fallback is not null) CopyText(fallback.Title);
    }

    private static void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }
}
