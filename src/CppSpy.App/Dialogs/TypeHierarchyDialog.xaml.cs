using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Dialogs;

public enum HierarchyNodeKind { Type, Method, Group }

public sealed record HierarchyNode(HierarchyNodeKind Kind, int Id, int Group, string Text, IReadOnlyList<long> Path);

public partial class TypeHierarchyDialog : Window
{
    private const long MethodKeyBase = 1L << 32;
    private const int GroupBases = 0, GroupInterfaces = 1, GroupImplementers = 2, GroupDerived = 3, GroupOverrides = 4, GroupOverriddenBy = 5, GroupDeclaredIn = 6;

    private readonly Il2CppProgram _program;
    private readonly TypeHierarchy _index;
    private readonly Action<int> _openType;
    private readonly Action<int> _openMethod;
    private readonly int _rootType;
    private readonly int _rootMethod;

    public TypeHierarchyDialog(Window owner, Il2CppProgram program, TypeHierarchy index, int type, int method, Action<int> openType, Action<int> openMethod)
    {
        InitializeComponent();
        Owner = owner;
        _program = program;
        _index = index;
        _rootType = type;
        _rootMethod = method;
        _openType = openType;
        _openMethod = openMethod;
        Title = method >= 0 ? $"Method Overrides - {MethodName(method)}" : $"Type Hierarchy - {_program.TypeName(type)}";
        Loaded += (_, _) => Filter.Focus();
        Filter.TextChanged += (_, _) => Populate();
        Populate();
    }

    private void Populate()
    {
        Tree.Items.Clear();
        var root = _rootMethod >= 0 ? MethodNode(_rootMethod, Array.Empty<long>()) : TypeNode(_rootType, Array.Empty<long>());
        var rootItem = Create(root);
        Tree.Items.Add(rootItem);
        rootItem.IsExpanded = true;
    }

    private void OnExpanded(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not TreeViewItem item || item.Tag is not HierarchyNode node) return;
        if (item.Items.Count != 1 || item.Items[0] is not TreeViewItem { Tag: null }) return;
        item.Items.Clear();
        foreach (var child in Children(node)) item.Items.Add(Create(child));
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Tree.SelectedItem is not TreeViewItem { Tag: HierarchyNode { Kind: not HierarchyNodeKind.Group } node }) return;
        if (node.Kind == HierarchyNodeKind.Type) _openType(node.Id);
        else _openMethod(node.Id);
        e.Handled = true;
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private TreeViewItem Create(HierarchyNode node)
    {
        var item = new TreeViewItem { Header = node.Text, Tag = node };
        if (node.Kind == HierarchyNodeKind.Group || HasChildren(node))
        {
            item.Items.Add(new TreeViewItem { Header = "loading...", Tag = null });
            item.Expanded += OnExpanded;
        }
        return item;
    }

    private bool HasChildren(HierarchyNode node) => node.Kind switch
    {
        HierarchyNodeKind.Type => Groups(node).Count > 0,
        HierarchyNodeKind.Method => Groups(node).Count > 0,
        _ => true,
    };

    private List<HierarchyNode> Children(HierarchyNode node)
    {
        if (node.Kind != HierarchyNodeKind.Group) return Groups(node);
        var owner = node.Path[^1];
        bool methodOwner = owner >= MethodKeyBase;
        int id = (int)(methodOwner ? owner - MethodKeyBase : owner);
        return node.Group switch
        {
            GroupBases => TypeNodes(_index.Bases(id), node.Path),
            GroupInterfaces => TypeNodes(_index.Interfaces(id), node.Path),
            GroupImplementers => TypeNodes(_index.Implementers(id), node.Path),
            GroupDerived => TypeNodes(_index.DerivedTypes(id), node.Path),
            GroupOverrides => MethodNodes(_index.OverriddenMethod(id) is { } baseMethod ? new[] { baseMethod } : Array.Empty<int>(), node.Path),
            GroupOverriddenBy => MethodNodes(_index.Overriders(id), node.Path),
            GroupDeclaredIn => MethodOwnerNodes(id, node.Path),
            _ => new List<HierarchyNode>(),
        };
    }

    private List<HierarchyNode> Groups(HierarchyNode node)
    {
        var groups = new List<HierarchyNode>();
        if (node.Kind == HierarchyNodeKind.Type)
        {
            int type = node.Id;
            if (_index.Bases(type).Count > 0) groups.Add(GroupNode(node, GroupBases, "base classes"));
            bool isInterface = IsInterface(type);
            if (isInterface && _index.Implementers(type).Count > 0) groups.Add(GroupNode(node, GroupImplementers, "implementers"));
            if (!isInterface && _index.Interfaces(type).Count > 0) groups.Add(GroupNode(node, GroupInterfaces, "interfaces"));
            if (_index.DerivedTypes(type).Count > 0) groups.Add(GroupNode(node, GroupDerived, "derived types"));
        }
        else if (node.Kind == HierarchyNodeKind.Method)
        {
            int method = node.Id;
            if (_index.OverriddenMethod(method) is not null) groups.Add(GroupNode(node, GroupOverrides, "overrides"));
            if (_index.Overriders(method).Count > 0) groups.Add(GroupNode(node, GroupOverriddenBy, "overridden by"));
            groups.Add(GroupNode(node, GroupDeclaredIn, "declared in"));
        }
        return groups;
    }

    private HierarchyNode GroupNode(HierarchyNode owner, int group, string text) =>
        new(HierarchyNodeKind.Group, owner.Id, group, text, owner.Path);

    private List<HierarchyNode> TypeNodes(IEnumerable<int> types, IReadOnlyList<long> ownerPath)
    {
        var nodes = new List<HierarchyNode>();
        foreach (int type in types)
        {
            if (ownerPath.Contains(type)) continue;
            var node = TypeNode(type, ownerPath);
            if (MatchesFilter(node.Text)) nodes.Add(node);
        }
        return nodes;
    }

    private List<HierarchyNode> MethodNodes(IEnumerable<int> methods, IReadOnlyList<long> ownerPath)
    {
        var nodes = new List<HierarchyNode>();
        foreach (int method in methods)
        {
            if (ownerPath.Contains(MethodKeyBase + method)) continue;
            var node = MethodNode(method, ownerPath);
            if (MatchesFilter(node.Text)) nodes.Add(node);
        }
        return nodes;
    }

    private List<HierarchyNode> MethodOwnerNodes(int method, IReadOnlyList<long> ownerPath)
    {
        int type = _program.Methods[method].TypeIndex;
        return new List<HierarchyNode> { TypeNode(type, ownerPath) };
    }

    private HierarchyNode TypeNode(int type, IReadOnlyList<long> ownerPath) =>
        new(HierarchyNodeKind.Type, type, 0, _program.TypeName(type), Extend(ownerPath, type));

    private HierarchyNode MethodNode(int method, IReadOnlyList<long> ownerPath) =>
        new(HierarchyNodeKind.Method, method, 0, MethodName(method), Extend(ownerPath, MethodKeyBase + method));

    private string MethodName(int method)
    {
        var info = _program.Methods[method];
        return $"{_program.TypeName(info.TypeIndex, full: false)}.{info.Name}";
    }

    private bool IsInterface(int type) => type < _program.Types.Length && _program.Types[type].IsInterface;

    private bool MatchesFilter(string text)
    {
        string filter = Filter.Text.Trim();
        return filter.Length == 0 || text.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<long> Extend(IReadOnlyList<long> path, long key)
    {
        var extended = new long[path.Count + 1];
        for (int i = 0; i < path.Count; i++) extended[i] = path[i];
        extended[^1] = key;
        return extended;
    }
}
