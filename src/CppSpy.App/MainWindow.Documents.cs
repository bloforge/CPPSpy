using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CppSpy.App.Dialogs;
using CppSpy.App.Documents;
using CppSpy.App.Services;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Explorer;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Packages;

namespace CppSpy.App;

public partial class MainWindow
{
    private sealed class TabEntry
    {
        public required TabItem Tab { get; init; }
        public required TextBlock Title { get; init; }
        public required string Key { get; set; }
        public required UIElement Content { get; set; }
        public bool Preview { get; set; }
        public bool IsStale { get; set; }
        public Func<(UIElement Content, string Title)>? Create { get; set; }
    }

    private readonly Dictionary<string, TabEntry> _tabs = new();
    private TabEntry? _previewTab;
    private readonly NavigationHistory _history = new();
    private const int MaxRecentPicks = 30;
    private readonly List<ExplorerNode> _recentPicks = new();
    private bool _navigatingHistory;
    private SearchDialog? _search;
    private bool _restoringTabs;

    private TabEntry OpenDoc(string key, Func<(UIElement Content, string Title)> create, bool preview)
    {
        if (_tabs.TryGetValue(key, out var existing))
        {
            Tabs.SelectedItem = existing.Tab;
            if (!preview) Promote(existing);
            return existing;
        }

        var (content, title) = create();
        if (preview && _previewTab is { } previewTab)
        {
            _tabs.Remove(previewTab.Key);
            previewTab.Key = key;
            previewTab.Content = content;
            previewTab.IsStale = false;
            previewTab.Tab.Content = content;
            previewTab.Title.Text = title;
            _tabs[key] = previewTab;
            Tabs.SelectedItem = previewTab.Tab;
            return previewTab;
        }

        var entry = MakeTab(key, title, content, preview);
        _tabs[key] = entry;
        Tabs.Items.Add(entry.Tab);
        Tabs.SelectedItem = entry.Tab;
        if (preview) _previewTab = entry;
        UpdateWelcome();
        PersistTabs();
        return entry;
    }

    private TabEntry MakeTab(string key, string title, UIElement content, bool preview)
    {
        var titleBlock = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        var close = new Button
        {
            Content = "",
            FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            Padding = new Thickness(5, 3, 5, 3),
            Margin = new Thickness(8, 0, 0, 0),
            BorderThickness = new Thickness(0),
            Background = System.Windows.Media.Brushes.Transparent,
            FontSize = 9,
            Tag = "caption",
        };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(titleBlock);
        header.Children.Add(close);

        var tab = new TabItem { Header = header, Content = content };
        var entry = new TabEntry { Tab = tab, Title = titleBlock, Key = key, Content = content, Preview = preview };
        if (preview) titleBlock.FontStyle = FontStyles.Italic;

        close.Click += (_, _) => CloseTab(entry);
        header.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) CloseTab(entry); };
        header.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Promote(entry); };

        var menu = new ContextMenu();
        void Item(string text, Action action) { var menuItem = new MenuItem { Header = text }; menuItem.Click += (_, _) => action(); menu.Items.Add(menuItem); }
        Item("Close", () => CloseTab(entry));
        Item("Close others", () => { foreach (var t in _tabs.Values.Where(t => t != entry).ToList()) CloseTab(t); });
        Item("Close all", CloseAllTabs);
        menu.Items.Add(new Separator());
        Item("Keep open", () => Promote(entry));
        header.ContextMenu = menu;
        return entry;
    }

    private void Promote(TabEntry entry)
    {
        if (!entry.Preview) return;
        entry.Preview = false;
        entry.Title.FontStyle = FontStyles.Normal;
        if (_previewTab == entry) _previewTab = null;
        PersistTabs();
    }

    private void CloseTab(TabEntry entry)
    {
        if (entry.Content is AssetBrowserDocument { HasUnsavedChanges: true } && MessageBox.Show(this, "this asset browser has unsaved changes. Close it anyway?", "Close tab", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        if (entry.Content is ScriptEditorDocument { HasUnappliedChanges: true } script && !ConfirmDropEdits($"{script.Title} has edits that are not applied. Close it anyway?")) return;
        Tabs.Items.Remove(entry.Tab);
        _tabs.Remove(entry.Key);
        if (_previewTab == entry) _previewTab = null;
        UpdateWelcome();
        PersistTabs();
    }

    private bool ConfirmDropEdits(string message) =>
        MessageBox.Show(this, message, "Unapplied script", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private bool ConfirmDropScripts()
    {
        var titles = _tabs.Values.Select(entry => entry.Content).OfType<ScriptEditorDocument>().Where(script => script.HasUnappliedChanges).Select(script => script.Title).ToList();
        return titles.Count == 0 || ConfirmDropEdits($"{string.Join(", ", titles)}: edits that are not applied will be lost. Continue?");
    }

    private void CloseCurrentTab()
    {
        if (CurrentTab() is { } tab) CloseTab(tab);
    }

    private void CloseAllTabs()
    {
        foreach (var entry in _tabs.Values)
            (entry.Content as IDisposable)?.Dispose();
        Tabs.Items.Clear();
        _tabs.Clear();
        _previewTab = null;
        UpdateWelcome();
        PersistTabs();
    }

    private void PersistTabs()
    {
        if (_ws is null || _restoringTabs) return;
        var keys = new List<TabKey>();
        foreach (var item in Tabs.Items.OfType<TabItem>())
            if (_tabs.Values.FirstOrDefault(entry => entry.Tab == item) is { Preview: false } saved && TabKey.TryParse(saved.Key, out var key))
                keys.Add(key);
        _ws.SaveTabs(keys);
    }

    private void RestoreOpenTabs(IReadOnlyList<TabKey> saved)
    {
        if (_ws is null || saved.Count == 0) return;
        var workspace = _ws;
        _navigatingHistory = true;
        try
        {
            int types = workspace.Il2Cpp?.Types.Length ?? 0;
            foreach (var tab in saved)
            {
                int typeDef = tab.Kind != "fn" && tab.Value < (ulong)types ? (int)tab.Value : -1;
                if (tab.Kind == "fn" && workspace.Image.FunctionAt(tab.Value) is { } function) AddUnloadedTab($"fn:{function.Addr:X}", function.DisplayName, () => CreateFunctionDocument(workspace, workspace.Image.FunctionAt(function.Addr) ?? function));
                else if (tab.Kind == "type" && typeDef >= 0) AddUnloadedTab($"type:{typeDef}", workspace.Il2Cpp!.Names.Type(typeDef), () => CreateTypeDocument(workspace, typeDef));
                else if (tab.Kind == "script" && typeDef >= 0) AddUnloadedTab($"script:{typeDef}", workspace.Il2Cpp!.Names.Type(typeDef) + ".cs", () => CreateScriptDocument(workspace, typeDef));
            }
            if (Tabs.Items.Count > 0) Tabs.SelectedIndex = Tabs.Items.Count - 1;
        }
        finally
        {
            _navigatingHistory = false;
        }
        UpdateWelcome();
    }

    private void AddUnloadedTab(string key, string title, Func<(UIElement Content, string Title)> create)
    {
        if (_tabs.ContainsKey(key)) return;
        var entry = MakeTab(key, title, new Grid(), preview: false);
        entry.Create = create;
        _tabs[key] = entry;
        Tabs.Items.Add(entry.Tab);
        if (Tabs.SelectedItem == entry.Tab) LoadTab(entry);
    }

    private static void LoadTab(TabEntry entry)
    {
        if (entry.Create is { } create)
        {
            entry.Create = null;
            entry.IsStale = false;
            (entry.Content, entry.Title.Text) = create();
            entry.Tab.Content = entry.Content;
        }
        if (!entry.IsStale) return;
        entry.IsStale = false;
        (entry.Content as IDocumentView)?.RefreshContent();
    }

    private void RefreshDocuments()
    {
        foreach (var entry in _tabs.Values) entry.IsStale = entry.Content is IDocumentView;
        if (CurrentTab() is { } current) LoadTab(current);
    }

    private TabEntry? CurrentTab() => Tabs.SelectedItem is TabItem selected ? _tabs.Values.FirstOrDefault(entry => entry.Tab == selected) : null;

    private void UpdateWelcome() => Welcome.Visibility = Tabs.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs) return;
        UpdateWelcome();
        if (CurrentTab() is { } current)
        {
            LoadTab(current);
            HoverMotion.FadeIn(current.Content);
        }
        if (CurrentTab()?.Content is FunctionDocument { SelectedRow: { } row } doc) OnInstructionSelected(doc, row.Addr);
        else if (CurrentTab()?.Content is FunctionDocument functionDoc) UpdateXRefs(functionDoc.Function, functionDoc.Function.Addr, false);
        else if (CurrentTab()?.Content is TypeDocument or ScriptDocument) XRefs.Clear();
    }

    private FunctionDocument? CurrentFunctionDocument() => CurrentTab()?.Content as FunctionDocument;
    private Function? CurrentFunction() => CurrentFunctionDocument()?.Function;
    private IEnumerable<FunctionDocument> FunctionDocuments => _tabs.Values.Select(t => t.Content).OfType<FunctionDocument>();

    private (UIElement Content, string Title) CreateFunctionDocument(Workspace workspace, Function function)
    {
        var doc = new FunctionDocument(workspace, function);
        doc.AddressSelected += a => OnInstructionSelected(doc, a);
        doc.Navigate += a => NavigateTo(a);
        doc.ActionRequested += (act, row) => HandleAction(doc, act, row);
        doc.RefActivated += HandleRef;
        doc.VariableRenameRequested += RenameVariable;
        return (doc, doc.Title);
    }

    private (UIElement Content, string Title) CreateTypeDocument(Workspace workspace, int typeDef)
    {
        var doc = new TypeDocument(workspace, typeDef);
        doc.RefActivated += HandleRef;
        doc.VariableRenameRequested += RenameVariable;
        return (doc, doc.Title);
    }

    private (UIElement Content, string Title) CreateScriptDocument(Workspace workspace, int typeDef)
    {
        var doc = new ScriptDocument(workspace, typeDef);
        doc.RefActivated += HandleRef;
        doc.VariableRenameRequested += RenameVariable;
        return (doc, doc.Title);
    }

    private void OpenFunction(Function function, ulong focusAddr = 0, bool preview = false)
    {
        if (_ws is null) return;
        var workspace = _ws;
        var entry = OpenDoc($"fn:{function.Addr:X}", () => CreateFunctionDocument(workspace, function), preview);
        Visit(new Location("fn", (long)function.Addr, (long)focusAddr));
        if (entry.Content is FunctionDocument functionDocument)
        {
            if (focusAddr != 0 && focusAddr != function.Addr) functionDocument.SelectAddress(focusAddr);
            UpdateXRefs(function, focusAddr != 0 ? focusAddr : function.Addr, false);
        }
    }

    private void OpenType(int typeDef, int method = -1, int field = -1, bool preview = false)
    {
        if (_ws?.Il2Cpp is null || typeDef < 0 || typeDef >= _ws.Il2Cpp.Types.Length) return;
        var workspace = _ws;
        var entry = OpenDoc($"type:{typeDef}", () => CreateTypeDocument(workspace, typeDef), preview);
        if (entry.Content is TypeDocument typeDocument)
        {
            if (method >= 0) typeDocument.ScrollToMethod(method);
            else if (field >= 0) typeDocument.ScrollToField(field);
        }
        Visit(new Location("type", typeDef, method + 1, field + 1));
        XRefs.Clear();
    }

    private void OpenScript(int typeDef, int method = -1, bool preview = false)
    {
        if (_ws?.Il2Cpp is null || typeDef < 0 || typeDef >= _ws.Il2Cpp.Types.Length) return;
        var workspace = _ws;
        var entry = OpenDoc($"script:{typeDef}", () => CreateScriptDocument(workspace, typeDef), preview);
        if (entry.Content is ScriptDocument scriptDocument && method >= 0) scriptDocument.ScrollToMethod(method);
        Visit(new Location("script", typeDef, method + 1));
        XRefs.Clear();
    }

    private void OpenMethod(int methodIndex, bool preview = false)
    {
        if (_ws?.Il2Cpp is not { } program || methodIndex < 0 || methodIndex >= program.Methods.Length) return;
        var managedMethod = program.Methods[methodIndex];
        if (managedMethod.Address != 0 && _ws.Image.FunctionAt(managedMethod.Address) is { } function) OpenFunction(function, 0, preview);
        else OpenType(managedMethod.TypeIndex, method: methodIndex, preview: preview);
    }

    private void OpenHex(long offset, bool preview = false)
    {
        if (_ws is null) return;
        var entry = OpenDoc("hex", () =>
        {
            var view = new HexView(_ws.Image);
            view.OffsetSelected += fileOffset =>
                StatusAddr.Text = _ws?.Image.OffsetToVaddr((ulong)fileOffset) is { } address ? $"0x{address:X}" : $"file +0x{fileOffset:X}";
            view.PatchRequested += HexPatchRequested;
            return (view, "Hex");
        }, preview);
        var hex = (HexView)entry.Content;
        hex.Dispatcher.BeginInvoke(() => hex.GoToOffset(offset), DispatcherPriority.Loaded);
        Visit(new Location("hex", offset));
    }

    private void OpenSymbols()
    {
        if (_ws is null) return;
        OpenDoc("symbols", () =>
        {
            var view = new SymbolsView(_ws.Image);
            view.Navigate += a => NavigateTo(a);
            return (view, "Imports/Exports");
        }, preview: false);
    }

    private void NavigateTo(ulong address)
    {
        if (_ws is null) return;
        var image = _ws.Image;
        if (image.FunctionAt(address) is { } function) OpenFunction(function, address == function.Addr ? 0 : address);
        else if (image.VaddrToOffset(address) is { } offset) OpenHex((long)offset);
        else StatusState.Text = $"0x{address:X} is not mapped in the file";
    }

    private void ActivateNode(ExplorerNode node, bool preview)
    {
        if (_ws is null) return;
        var program = _ws.Il2Cpp;
        switch (node.Tag)
        {
            case Function function: OpenFunction(function, 0, preview); break;
            case TypeTag typeTag: OpenType(typeTag.TypeDef, preview: preview); break;
            case ScriptTag scriptTag: OpenScript(scriptTag.TypeDef, preview: preview); break;
            case MethodTag methodTag: OpenMethod(methodTag.Method, preview); break;
            case FieldTag fieldTag when program is not null: OpenType(program.Index.FieldOwner(fieldTag.Field), field: fieldTag.Field, preview: preview); break;
            case PropertyTag propertyTag: OpenType(propertyTag.TypeDef, method: propertyTag.Method, preview: preview); break;
            case EventTag eventTag: OpenType(eventTag.TypeDef, method: eventTag.Method, preview: preview); break;
            case LiteralTag literalTag when program is not null:
                StatusState.Text = $"String literal #{literalTag.Index}: \"{ExplorerBuilder.Preview(program.Meta.GetStringLiteral(literalTag.Index), 200)}\"";
                if (!preview) _ = GoToStringUseAsync(literalTag.Index);
                break;
            case DetectedString detected: OpenHex((long)detected.Offset, preview); break;
            case Section { HasFileData: true } section: OpenHex((long)section.Offset, preview); break;
            case Segment { FileSize: > 0 } segment: OpenHex((long)segment.Offset, preview); break;
            case Bookmark bookmark: NavigateTo(bookmark.Addr); break;
            case JniEntry jni: NavigateTo(jni.Addr); break;
            case PackageFile file: _ = OpenPackageFileAsync(file, preview); break;
            case Patch patch: OpenHex(patch.Offset, preview); break;
            case HookTag hookTag when !preview: OpenHookTarget(hookTag.Id); break;
            case Symbol { PltAddr: not 0 } symbol: NavigateTo(symbol.PltAddr); break;
            case Symbol { Addr: not 0 } symbol: NavigateTo(symbol.Addr); break;
            case Symbol symbol:
                StatusState.Text = $"import: {symbol.Name}" + (symbol.Library is { } library ? $" (from {library})" : "");
                break;
        }
    }

    private void HandleRef(CodeRef reference)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        switch (reference.Kind)
        {
            case RefKind.Type: OpenType(reference.Id); break;
            case RefKind.Method or RefKind.GenericMethod: OpenMethod(reference.Id); break;
            case RefKind.Field: OpenType(program.Index.FieldOwner(reference.Id), field: reference.Id); break;
            case RefKind.Property or RefKind.Event: break;
        }
    }

    private void Visit(Location where)
    {
        if (!_navigatingHistory) _history.Visit(where);
    }

    private void GoBack() { if (_history.Back() is { } location) Replay(location); }
    private void GoForward() { if (_history.Forward() is { } location) Replay(location); }

    private void Replay(Location location)
    {
        if (_ws is null) return;
        _navigatingHistory = true;
        try
        {
            switch (location.Kind)
            {
                case "fn" when _ws.Image.FunctionAt((ulong)location.A) is { } function: OpenFunction(function, (ulong)location.B); break;
                case "type": OpenType((int)location.A, (int)location.B - 1, (int)location.C - 1); break;
                case "script": OpenScript((int)location.A, (int)location.B - 1); break;
                case "hex": OpenHex(location.A); break;
            }
        }
        finally { _navigatingHistory = false; }
    }

    private void OnInstructionSelected(FunctionDocument doc, ulong address)
    {
        if (_ws is null || CurrentTab()?.Content != doc) return;
        StatusAddr.Text = $"0x{address:X}";
        UpdateXRefs(doc.Function, address, preferInstruction: true);

        if (_tabs.TryGetValue("hex", out var hex) && _ws.Image.VaddrToOffset(address) is { } offset)
            ((HexView)hex.Content).GoToOffset((long)offset);
    }

    private void UpdateXRefs(Function function, ulong address, bool preferInstruction)
    {
        if (_ws is null) return;
        var image = _ws.Image;
        var referencesTo = image.XRefs.To(address);
        var referencesFrom = image.XRefs.From(address);
        if (preferInstruction && (referencesTo.Count > 0 || referencesFrom.Count > 0))
        {
            XRefs.Show(image, $"0x{address:X} in {function.DisplayName}", referencesTo, referencesFrom);
            return;
        }
        XRefs.Show(image, function.DisplayName, image.XRefs.To(function.Addr),
            image.XRefs.FromRange(function.Addr, function.End).Where(x => !(x.Kind == XRefKind.Jump && function.Contains(x.Dst))));
    }

    private void Jump()
    {
        if (_ws is null) return;
        string? text = InputDialog.Ask(this, "Jump to address", "Address (hex) or name:", "",
            "Examples: 0x11008   11008   Java_com_example_Foo_hello   unnamed_function_00011034+0x10   Game.Player.Heal",
            t => AddressResolver.Resolve(_ws.Image, t).Error);
        if (text is null) return;
        NavigateTo(AddressResolver.Resolve(_ws.Image, text).Unwrap());
    }

    private void GoToAnything()
    {
        if (_ws is null) return;
        var workspace = _ws;
        var recent = _recentPicks.ToList();
        var pool = new Lazy<IReadOnlyList<ExplorerNode>>(() => SearchPool.Build(workspace.Image), LazyThreadSafetyMode.ExecutionAndPublication);
        var palette = new PaletteWindow(this, "Go to type, method, field, function or string...", query =>
        {
            var items = new List<PaletteItem>();
            if (query.Length == 0)
            {
                foreach (var node in recent) items.Add(new PaletteItem(node.Title, node.Detail, NodeStyle.For(node.Kind), node));
                return items;
            }
            if (query.Length < 2) return items;
            if (query.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(query.AsSpan(2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var address))
                items.Add(new PaletteItem($"go to 0x{address:X}", "address", NodeStyle.For(NodeKind.Function), address));
            foreach (var node in SearchPool.Rank(pool.Value, query, 120))
                items.Add(new PaletteItem(node.Title, node.Detail, NodeStyle.For(node.Kind), node));
            return items;
        }, item =>
        {
            if (item.Tag is ulong address) { NavigateTo(address); return; }
            if (item.Tag is not ExplorerNode selectedNode) return;
            RememberPick(selectedNode);
            ActivateNode(selectedNode, false);
        }, showAllWhenEmpty: true);
        palette.Show();
    }

    private void RememberPick(ExplorerNode node)
    {
        _recentPicks.RemoveAll(picked => picked.Kind == node.Kind && picked.Title == node.Title);
        _recentPicks.Insert(0, node);
        if (_recentPicks.Count > MaxRecentPicks) _recentPicks.RemoveRange(MaxRecentPicks, _recentPicks.Count - MaxRecentPicks);
    }

    private void ShowCommandPalette()
    {
        var commands = new List<RoutedUICommand>();
        foreach (var info in typeof(AppCommands).GetFields())
            if (info.GetValue(null) is RoutedUICommand command) commands.Add(command);
        commands.AddRange(new[] { ApplicationCommands.Open, ApplicationCommands.Save, ApplicationCommands.SaveAs });
        var palette = new PaletteWindow(this, "Type a command...", query =>
            commands.Where(c => c.Text.Replace("_", "").Contains(query, StringComparison.OrdinalIgnoreCase) || query.Length == 0)
                .Select(c => new PaletteItem(c.Text.Replace("_", "").Replace("&&", "&"), c.InputGestures.OfType<KeyGesture>().FirstOrDefault()?.GetDisplayStringForCulture(System.Globalization.CultureInfo.CurrentCulture), NodeStyle.For(NodeKind.Group), c))
                .ToList(),
            item =>
            {
                if (item.Tag is RoutedUICommand routedCommand && routedCommand.CanExecute(null, this)) routedCommand.Execute(null, this);
            }, showAllWhenEmpty: true);
        palette.Show();
    }

    private void ShowSearch()
    {
        if (_ws is null) return;
        if (_search is null || !_search.IsLoaded)
        {
            _search = new SearchDialog(this, _ws, addr => NavigateTo(addr));
            _search.Closed += (_, _) => _search = null;
            _search.Show();
        }
        _search.Activate();
        _search.FocusQuery();
    }
}
