using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Explorer;

namespace CppSpy.App.Controls;

public enum SidebarTab { Types, Scripts, Functions, Strings, Binary, Secrets, Hooks }

public partial class SidebarView : UserControl
{
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private Workspace? _ws;
    private int _generation;
    private bool _built;
    private bool _initialized;
    private readonly HashSet<SidebarTab> _populated = new();
    private List<SecretFinding>? _secretsCache;

    public SidebarView()
    {
        InitializeComponent();
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await ApplyFilterAsync(); };
        foreach (var tree in new[] { TypesTree, ScriptsTree, FunctionsTree, StringsTree, BinaryTree, SecretsTree, HooksTree })
        {
            tree.NodeActivated += (n, preview) => NodeActivated?.Invoke(n, preview);
            tree.ExportScriptsRequested += nodes => ExportScriptsRequested?.Invoke(nodes);
            tree.FindUsagesRequested += node => FindUsagesRequested?.Invoke(node);
            tree.HierarchyRequested += node => HierarchyRequested?.Invoke(node);
            tree.FindAssetsRequested += node => FindAssetsRequested?.Invoke(node);
            tree.HookRequested += (node, action) => HookRequested?.Invoke(node, action);
            tree.RemoveHookRequested += node => RemoveHookRequested?.Invoke(node);
            tree.ToggleHookRequested += node => ToggleHookRequested?.Invoke(node);
            tree.RevertPatchRequested += node => RevertPatchRequested?.Invoke(node);
            tree.SaveFileRequested += node => SaveFileRequested?.Invoke(node);
            tree.NoteRequested += node => NoteRequested?.Invoke(node);
            tree.CSharpHookRequested += node => CSharpHookRequested?.Invoke(node);
            tree.ScriptEditRequested += node => ScriptEditRequested?.Invoke(node);
            tree.ScriptDeleteRequested += node => ScriptDeleteRequested?.Invoke(node);
        }
        TypesTree.EmptyMessage = "No managed types.\nLoad a global-metadata.dat\n(File > Load global-metadata.dat).";
        ScriptsTree.EmptyMessage = "No scripts.\nLoad a global-metadata.dat\nto list the game's scripts.";
        FunctionsTree.EmptyMessage = "no functions found";
        StringsTree.EmptyMessage = "no strings found";
        HooksTree.EmptyMessage = "No hooks yet.\nRight-click a method, property, field,\nclass or string to add one.";
        SecretsTree.EmptyMessage = "Nothing found.\nChecked every string and managed\nliteral for known secret shapes.";
        _initialized = true;
        ShowTab(SidebarTab.Functions);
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

    public SidebarTab Current { get; private set; } = SidebarTab.Functions;

    public ExplorerNode? SelectedNode => TreeFor(Current).SelectedNode;

    private ExplorerTree TreeFor(SidebarTab tab) => tab switch
    {
        SidebarTab.Types => TypesTree,
        SidebarTab.Scripts => ScriptsTree,
        SidebarTab.Strings => StringsTree,
        SidebarTab.Binary => BinaryTree,
        SidebarTab.Secrets => SecretsTree,
        SidebarTab.Hooks => HooksTree,
        _ => FunctionsTree,
    };

    public void Attach(Workspace? workspace)
    {
        _ws = workspace;
        _populated.Clear();
        _secretsCache = null;
        _built = false;
        Filter.Clear();
        foreach (var tree in new[] { TypesTree, ScriptsTree, FunctionsTree, StringsTree, BinaryTree, SecretsTree, HooksTree })
        {
            tree.Program = workspace?.Il2Cpp;
            tree.Clear();
        }

        bool il2cpp = workspace?.Il2Cpp is not null;
        TabTypes.Visibility = il2cpp ? Visibility.Visible : Visibility.Collapsed;
        TabScripts.Visibility = il2cpp ? Visibility.Visible : Visibility.Collapsed;
        TabHooks.Visibility = il2cpp ? Visibility.Visible : Visibility.Collapsed;
        if (workspace is null) { Summary.Text = ""; return; }

        _built = true;
        SelectTab(il2cpp ? SidebarTab.Types : SidebarTab.Functions);
        Summary.Text = SummaryText();
    }

    private string SummaryText()
    {
        if (_ws is null) return "";
        var image = _ws.Image;
        string n(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
        return _ws.Il2Cpp is { } program
            ? $"{n(program.Types.Length)} types · {n(image.Functions.Count)} functions · {n(image.Strings.Count + program.Meta.StringLiterals.Length)} strings"
            : $"{n(image.Functions.Count)} functions · {n(image.Strings.Count)} strings";
    }

    public void SelectTab(SidebarTab tab)
    {
        var button = tab switch
        {
            SidebarTab.Types => TabTypes,
            SidebarTab.Scripts => TabScripts,
            SidebarTab.Strings => TabStrings,
            SidebarTab.Binary => TabBinary,
            SidebarTab.Secrets => TabSecrets,
            SidebarTab.Hooks => TabHooks,
            _ => TabFunctions,
        };
        if (button.IsChecked == true) ShowTab(tab); else button.IsChecked = true;
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (_initialized && sender is RadioButton { Tag: string tabName } && Enum.TryParse<SidebarTab>(tabName, out var tab)) ShowTab(tab);
    }

    private void ShowTab(SidebarTab tab)
    {
        Current = tab;
        foreach (SidebarTab t in Enum.GetValues<SidebarTab>())
            TreeFor(t).Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
        Hint.Text = tab switch
        {
            SidebarTab.Types => "Filter types, members, notes",
            SidebarTab.Scripts => "Filter scripts (e.g. GorillaPlayer)",
            SidebarTab.Functions => "Filter functions or addresses",
            SidebarTab.Strings => "Filter strings",
            SidebarTab.Secrets => "Filter findings",
            SidebarTab.Hooks => "Filter hooks",
            _ => "Filter sections, imports, exports",
        };
        if (!_built) return;
        _ = Populate(tab);
    }

    private async Task Populate(SidebarTab tab)
    {
        if (_ws is null) return;
        if (!string.IsNullOrWhiteSpace(Filter.Text)) { await ApplyFilterAsync(); return; }
        if (!_populated.Add(tab)) return;
        var workspace = _ws;
        if (tab == SidebarTab.Secrets) await EnsureSecretsAsync();
        var secrets = _secretsCache;
        var bookmarks = tab == SidebarTab.Binary ? workspace.Project.Bookmarks() : null;
        var hooks = tab == SidebarTab.Hooks ? workspace.Hooks() : null;
        var notes = tab == SidebarTab.Types ? workspace.Notes() : null;
        var roots = await Task.Run(() => Roots(workspace, tab, secrets, bookmarks, hooks, notes));
        if (workspace != _ws || !_populated.Contains(tab)) return;
        TreeFor(tab).SetRoots(roots);
    }

    private async Task EnsureSecretsAsync()
    {
        if (_secretsCache is not null || _ws is null) return;
        var workspace = _ws;
        var findings = await Task.Run(() => SecretScanner.Scan(workspace.Image));
        if (workspace == _ws) _secretsCache ??= findings;
    }

    private static IReadOnlyList<ExplorerNode> Roots(Workspace workspace, SidebarTab tab, List<SecretFinding>? secrets, List<Bookmark>? bookmarks, List<HookRecord>? hooks, Dictionary<string, string>? notes)
    {
        return tab switch
        {
            SidebarTab.Types when workspace.Il2Cpp is { } program => NoteNodes.TypesWithGroup(program, notes ?? new()),
            SidebarTab.Scripts when workspace.Il2Cpp is { } scriptsProgram => ExplorerBuilder.Scripts(scriptsProgram),
            SidebarTab.Functions => ExplorerBuilder.Functions(workspace.Image),
            SidebarTab.Strings => ExplorerBuilder.Strings(workspace.Image),
            SidebarTab.Binary when workspace.PackageFiles.Count > 0 => [.. ExplorerBuilder.Binary(workspace.Image, bookmarks!), PackageNodes.Group(workspace.PackageFiles)],
            SidebarTab.Binary => ExplorerBuilder.Binary(workspace.Image, bookmarks!),
            SidebarTab.Hooks => ExplorerBuilder.Hooks(hooks!),
            SidebarTab.Secrets when secrets is not null => ExplorerBuilder.Secrets(workspace.Image, secrets),
            _ => Array.Empty<ExplorerNode>(),
        };
    }

    public void RefreshBinary()
    {
        _populated.Remove(SidebarTab.Binary);
        if (_ws is not null && Current == SidebarTab.Binary && string.IsNullOrWhiteSpace(Filter.Text)) _ = Populate(SidebarTab.Binary);
    }

    public void RefreshTypes()
    {
        _populated.Remove(SidebarTab.Types);
        if (_ws is not null && Current == SidebarTab.Types && string.IsNullOrWhiteSpace(Filter.Text)) _ = Populate(SidebarTab.Types);
    }

    public void RefreshHooks()
    {
        _populated.Remove(SidebarTab.Hooks);
        if (_ws is not null && Current == SidebarTab.Hooks && string.IsNullOrWhiteSpace(Filter.Text)) _ = Populate(SidebarTab.Hooks);
    }

    public void RefreshActive()
    {
        if (_ws is null) return;
        _populated.Remove(Current);
        _ = Populate(Current);
    }

    public void SetFilter(string text) => Filter.Text = text;

    public void FocusFilter()
    {
        Filter.Focus();
        Filter.SelectAll();
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        Hint.Visibility = Filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _debounce.Stop();
        _debounce.Start();
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Filter.Clear(); e.Handled = true; }
        else if (e.Key == Key.Down) { TreeFor(Current).FocusSelection(); e.Handled = true; }
        else if (e.Key == Key.Enter) { _ = OpenFirstAsync(); e.Handled = true; }
    }

    private async Task OpenFirstAsync()
    {
        if (_debounce.IsEnabled)
        {
            _debounce.Stop();
            await ApplyFilterAsync();
        }
        if (string.IsNullOrWhiteSpace(Filter.Text)) TreeFor(Current).FocusSelection();
        else TreeFor(Current).OpenFirst();
    }

    private async Task ApplyFilterAsync()
    {
        if (_ws is null || !_built) return;
        var tab = Current;
        string query = Filter.Text.Trim();
        var tree = TreeFor(tab);
        int generation = ++_generation;

        if (query.Length == 0)
        {
            _populated.Remove(tab);
            await Populate(tab);
            Summary.Text = SummaryText();
            return;
        }

        var workspace = _ws;
        if (tab == SidebarTab.Secrets) await EnsureSecretsAsync();
        var secretsCache = _secretsCache;
        var hooks = tab == SidebarTab.Hooks ? workspace.Hooks() : new List<HookRecord>();
        var bookmarks = tab == SidebarTab.Binary ? workspace.Project.Bookmarks() : null;
        var notes = tab == SidebarTab.Types ? workspace.Notes() : null;
        IReadOnlyList<ExplorerNode> results = await Task.Run(() => tab switch
        {
            SidebarTab.Types when workspace.Il2Cpp is { } program => [.. NoteNodes.Search(program, notes!, query), .. ExplorerBuilder.SearchTypes(program, query)],
            SidebarTab.Scripts when workspace.Il2Cpp is { } scriptsProgram => ExplorerBuilder.SearchScripts(scriptsProgram, query),
            SidebarTab.Strings => ExplorerBuilder.SearchStrings(workspace.Image, query),
            SidebarTab.Binary => NodeFilter.Leaves(Roots(workspace, tab, null, bookmarks, null, null), query, 500),
            SidebarTab.Hooks => ExplorerBuilder.Hooks(hooks, query),
            SidebarTab.Secrets when secretsCache is not null => ExplorerBuilder.SearchSecrets(workspace.Image, secretsCache, query),
            SidebarTab.Secrets => Array.Empty<ExplorerNode>(),
            _ => ExplorerBuilder.SearchFunctions(workspace.Image, query),
        });
        if (generation != _generation || workspace != _ws) return;

        _populated.Remove(tab);
        tree.SetRoots(results, $"no matches for “{query}”");
        Summary.Text = results.Count == 0 ? "no matches" : $"{results.Count:N0} match(es)" + (results.Count >= ResultLimit(tab) ? " (showing the first ones)" : "");
    }

    private static int ResultLimit(SidebarTab tab) => tab switch
    {
        SidebarTab.Types => 1500,
        SidebarTab.Functions or SidebarTab.Strings => 1000,
        SidebarTab.Hooks or SidebarTab.Secrets => int.MaxValue,
        _ => 500,
    };
}
