using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.App.ViewModels;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.App.Views;

public enum DisasmAction { Comment, Rename, Bookmark, XRefs, Cfg, Patch, Nop }

public partial class DisasmView : UserControl
{
    private readonly Workspace _ws;
    private List<InstructionRow> _rows = new();

    public DisasmView(Workspace workspace, Function function)
    {
        InitializeComponent();
        _ws = workspace;
        Function = function;
        Reload();
    }

    public Function Function { get; }

    public InstructionRow? Selected => List.SelectedItem as InstructionRow;

    public event Action<ulong>? AddressSelected;

    public event Action<ulong>? TargetActivated;

    public event Action<DisasmAction, InstructionRow?>? ActionRequested;

    public void Reload()
    {
        ulong? previous = Selected?.Addr;
        var disasm = Analyzer.Prepare(_ws.Image, Function);
        if (!disasm.IsOk)
        {
            Header.Text = disasm.Error;
            List.ItemsSource = null;
            return;
        }

        var bookmarks = _ws.Project.Bookmarks().Select(b => b.Addr).ToHashSet();
        _rows = Function.Instructions.Select(i => new InstructionRow(i, _ws.Image, Function, bookmarks.Contains(i.Addr))).ToList();
        List.ItemsSource = _rows;
        RefreshHeader();
        if (previous is { } address) SelectAddress(address);
    }

    public void RefreshHeader()
    {
        var function = Function;
        string note = function.Note is null ? "" : $"   {function.Note}";
        string demangled = function.Demangled is not null && function.UserName is not null ? $"   [{function.Demangled}]" : "";
        Header.Text = $"{function.DisplayName}   0x{function.Addr:X} - 0x{function.End:X}   ({function.Size} bytes, {function.Instructions.Count} instructions){note}{demangled}";
    }

    public void RefreshAnnotations()
    {
        var bookmarks = _ws.Project.Bookmarks().Select(b => b.Addr).ToHashSet();
        foreach (var row in _rows)
        {
            row.Comment = _ws.Image.Comments.GetValueOrDefault(row.Addr, "");
            row.IsBookmarked = bookmarks.Contains(row.Addr);
        }
    }

    public void SelectAddress(ulong address)
    {
        var row = _rows.FirstOrDefault(r => r.Addr == address);
        if (row is null) return;
        List.SelectedItem = row;
        List.ScrollIntoView(row);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is InstructionRow row) AddressSelected?.Invoke(row.Addr);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e) => Follow();

    private void Follow()
    {
        if (Selected is { Target: { } target }) TargetActivated?.Invoke(target);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (e.Key)
        {
            case Key.OemSemicolon when !shift && !control: Request(DisasmAction.Comment); break;
            case Key.F2: Request(DisasmAction.Rename); break;
            case Key.B when control: Request(DisasmAction.Bookmark); break;
            case Key.X when !control: Request(DisasmAction.XRefs); break;
            case Key.G when control && shift: Request(DisasmAction.Cfg); break;
            case Key.P when control: Request(DisasmAction.Patch); break;
            case Key.Enter: Follow(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Request(DisasmAction action) => ActionRequested?.Invoke(action, Selected);

    private void OnContextMenuOpened(object sender, RoutedEventArgs e)
    {
        FollowItem.IsEnabled = Selected?.Target is not null;
        BookmarkItem.Header = Selected?.IsBookmarked == true ? "Remove bookmark" : "Add bookmark";
    }

    private void OnComment(object sender, RoutedEventArgs e) => Request(DisasmAction.Comment);
    private void OnRename(object sender, RoutedEventArgs e) => Request(DisasmAction.Rename);
    private void OnBookmark(object sender, RoutedEventArgs e) => Request(DisasmAction.Bookmark);
    private void OnFollow(object sender, RoutedEventArgs e) => Follow();
    private void OnXRefs(object sender, RoutedEventArgs e) => Request(DisasmAction.XRefs);
    private void OnCfg(object sender, RoutedEventArgs e) => Request(DisasmAction.Cfg);
    private void OnPatch(object sender, RoutedEventArgs e) => Request(DisasmAction.Patch);
    private void OnNop(object sender, RoutedEventArgs e) => Request(DisasmAction.Nop);

    private void OnCopyAddress(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row) TryCopy("0x" + row.AddrText);
    }

    private void OnCopyInstruction(object sender, RoutedEventArgs e)
    {
        if (Selected is { } row) TryCopy(row.AsmText);
    }

    private static void TryCopy(string text)
    {
        try { Clipboard.SetText(text); }
        catch (ExternalException)
        {
        }
    }
}
