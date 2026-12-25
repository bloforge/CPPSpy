using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CppSpy.App.Controls;
using CppSpy.App.Services;
using CppSpy.App.ViewModels;
using CppSpy.App.Views;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Documents;

public partial class FunctionDocument : UserControl, IDocumentView
{
    private readonly Workspace _ws;
    private CodeView? _cs, _cpp, _pseudo;
    private int _csGen, _cppGen, _pseudoGen;
    private DisasmView? _asm;
    private CfgView? _graph;
    private bool _loaded;
    private CodeView? _shownCode;
    private CodeAnchor? _sticky;

    public FunctionDocument(Workspace workspace, Function function)
    {
        InitializeComponent();
        _ws = workspace;
        Function = function;

        bool managed = ManagedMethod is not null;
        bool lifted = !managed && Liftable;
        CsBtn.Visibility = managed || lifted ? Visibility.Visible : Visibility.Collapsed;
        CppBtn.Visibility = managed || lifted ? Visibility.Visible : Visibility.Collapsed;
        PseudoBtn.Visibility = lifted ? Visibility.Collapsed : Visibility.Visible;
        _loaded = false;
        CsBtn.IsChecked = managed || lifted;
        AsmBtn.IsChecked = !managed;
        PseudoBtn.IsChecked = !managed && !lifted && !function.IsPlt;
        _loaded = true;
        Rebuild();
    }

    public Function Function { get; }
    public string Key => $"fn:{Function.Addr:X}";
    public string Title => Function.IsPlt ? Function.DisplayName : ShortName(Function.DisplayName);

    private MethodInfo? ManagedMethod =>
        _ws.Il2Cpp is { } program
            ? (Function.Il2CppMethod >= 0 ? program.Methods[Function.Il2CppMethod]
               : Function.Il2CppGeneric >= 0 ? program.Methods[program.GenericMethods[Function.Il2CppGeneric].MethodDefIndex] : null)
            : null;

    private bool Liftable => _ws.Il2Cpp is not null && !Function.IsPlt && Function.Size >= 4 && Function.Size <= Lifter.MaxFunctionBytes;

    public event Action<ulong>? AddressSelected;
    public event Action<ulong>? Navigate;
    public event Action<DisasmAction, InstructionRow?>? ActionRequested;
    public event Action<CodeRef>? RefActivated;
    public event Action<CodeRef, IReadOnlyList<string>>? VariableRenameRequested;

    public InstructionRow? SelectedRow => _asm?.Selected;

    public void SelectAddress(ulong address)
    {
        if (_asm is null) AsmBtn.IsChecked = true;
        Dispatcher.BeginInvoke(() => _asm?.SelectAddress(address), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public void ShowView(string view)
    {
        _loaded = false;
        CsBtn.IsChecked = view == "cs";
        CppBtn.IsChecked = view == "cpp";
        PseudoBtn.IsChecked = view == "pseudo";
        AsmBtn.IsChecked = view == "asm";
        GraphBtn.IsChecked = view == "graph";
        _loaded = true;
        Rebuild();
    }

    public void RefreshContent()
    {
        _asm?.Reload();
        _graph?.Rebuild();
        FillPseudo();
        FillCSharp();
        FillCpp();
        UpdateInfo();
    }

    public void RefreshAnnotations()
    {
        _asm?.RefreshAnnotations();
        FillPseudo();
        FillCSharp();
        FillCpp();
    }

    public void RefreshHeader()
    {
        _asm?.RefreshHeader();
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        var function = Function;
        string managed = ManagedMethod is { } method && _ws.Il2Cpp is { } program ? $"{program.MethodDisplay(method)}   " : "";
        Info.Text = $"{managed}0x{function.Addr:X}  {function.Size} bytes";
    }

    private void OnViewToggled(object sender, RoutedEventArgs e)
    {
        if (!_loaded) return;

        if (CsBtn.IsChecked != true && CppBtn.IsChecked != true && PseudoBtn.IsChecked != true && AsmBtn.IsChecked != true && GraphBtn.IsChecked != true)
        {
            _loaded = false;
            ((ToggleButton)sender).IsChecked = true;
            _loaded = true;
        }
        Rebuild();
    }

    private void OnLayoutToggled(object sender, RoutedEventArgs e)
    {
        if (_loaded) Rebuild();
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        var parts = new List<(string Title, string Text)>();
        if (CsBtn.IsChecked == true && _cs is not null) parts.Add((ManagedMethod is not null ? "C#" : "C# (lifted from machine code)", _cs.Text));
        if (CppBtn.IsChecked == true && _cpp is not null) parts.Add((ManagedMethod is not null ? "C++ (IL2CPP style)" : "C++ (lifted from machine code)", _cpp.Text));
        if (PseudoBtn.IsChecked == true && _pseudo is not null) parts.Add(("Pseudo C", _pseudo.Text));
        if (parts.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "switch on a text view (C#, C++ or Pseudo C) first", "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (parts.RemoveAll(part => part.Text.Length == 0) > 0 && parts.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "wait for decompiling to finish", "Nothing to export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        bool cppOnly = parts.TrueForAll(part => !part.Title.StartsWith("C#", StringComparison.Ordinal));
        string ext = cppOnly ? "cpp" : "cs";
        string name = ShortName(Function.DisplayName);
        foreach (char character in Path.GetInvalidFileNameChars()) name = name.Replace(character, '_');
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export decompiled source",
            Filter = cppOnly ? "C++ source (*.cpp)|*.cpp|All files (*.*)|*.*" : "C# source (*.cs)|*.cs|All files (*.*)|*.*",
            FileName = $"{name}.{ext}",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            string text = parts.Count == 1 ? parts[0].Text : string.Join("\n\n", parts.Select(p => $"// ---- {p.Title} ----\n{p.Text}"));
            File.WriteAllText(dialog.FileName, text, new System.Text.UTF8Encoding(false));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(Window.GetWindow(this), exception.Message, "Cannot write file", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Rebuild()
    {
        var panes = new List<(string, UIElement)>();
        if (CsBtn.IsChecked == true && (ManagedMethod is not null || Liftable)) { EnsureCSharp(); panes.Add((ManagedMethod is not null ? "C#" : "C# (lifted from machine code)", _cs!)); }
        if (CppBtn.IsChecked == true && (ManagedMethod is not null || Liftable)) { EnsureCpp(); panes.Add((ManagedMethod is not null ? "C++ (IL2CPP style)" : "C++ (lifted from machine code)", _cpp!)); }
        if (PseudoBtn.IsChecked == true) { EnsurePseudo(); panes.Add(("Pseudo C (best effort)", _pseudo!)); }
        if (AsmBtn.IsChecked == true) { EnsureAsm(); panes.Add(("Assembly", _asm!)); }
        if (GraphBtn.IsChecked == true) { EnsureGraph(); panes.Add(("Control flow graph", _graph!)); }

        var primary = panes.Select(pane => pane.Item2).OfType<CodeView>().FirstOrDefault();
        if (primary is not null && _shownCode is not null && primary != _shownCode && _shownCode.CaptureAnchor() is { } captured) _sticky = captured;

        foreach (var (_, el) in panes)
        {
            var parent = System.Windows.Media.VisualTreeHelper.GetParent(el);
            if (parent is Panel panel) panel.Children.Remove(el);
            else if (parent is Decorator decorator) decorator.Child = null;
            else if (parent is ContentControl contentControl) contentControl.Content = null;
        }
        Host.Stacked = StackBtn.IsChecked == true;
        Host.SetPanes(panes);
        if (primary is not null && primary != _shownCode && _sticky is { } anchor) primary.RestoreAnchor(anchor);
        if (primary is not null) _shownCode = primary;
        UpdateInfo();
    }

    private void EnsureCSharp()
    {
        if (_cs is not null) return;
        _cs = new CodeView { Syntax = "C#" };
        _cs.TooltipProvider = r => RefInfo.Describe(_ws, r);
        _cs.RefActivated += r => RefActivated?.Invoke(r);
        _cs.VariableRenameRequested += (r, names) => VariableRenameRequested?.Invoke(r, names);
        FillCSharp();
    }

    private async void FillCSharp()
    {
        if (_cs is null) return;
        if (_ws.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) { _cs.ShowMessage("no metadata is attached"); return; }
        int generation = ++_csGen;
        var managed = ManagedMethod;
        var function = Function;
        _cs.ShowMessage("decompiling...");
        var options = _ws.CSharpOptions;
        try
        {
            var doc = await Task.Run(() =>
            {
                if (managed is { } method)
                    return new CSharpWriter(program, new CSharpOptions { Annotations = options.Annotations, ShowAccessorMethods = true, BodyWriter = options.BodyWriter, ParameterRenames = _ws.VariableRenamesFor }).WriteMethod(method.Index);
                var builder = new SourceBuilder();
                builder.Line($"// {function.DisplayName}   0x{function.Addr:X}  {function.Size} bytes");
                decompiler.WriteNative(function, builder, null);
                return builder.Build();
            });
            if (generation == _csGen) _cs.SetDocument(doc);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            if (generation == _csGen) _cs.ShowMessage($"failed to decompile {function.DisplayName}: {exception.Message}");
        }
    }

    private void EnsureCpp()
    {
        if (_cpp is not null) return;
        _cpp = new CodeView { Syntax = "C++" };
        _cpp.TooltipProvider = r => RefInfo.Describe(_ws, r);
        _cpp.RefActivated += r => RefActivated?.Invoke(r);
        _cpp.VariableRenameRequested += (r, names) => VariableRenameRequested?.Invoke(r, names);
        FillCpp();
    }

    private async void FillCpp()
    {
        if (_cpp is null) return;
        if (_ws.Il2Cpp is not { } program || _ws.Decompiler is not { } decompiler) { _cpp.ShowMessage("no metadata is attached"); return; }
        int generation = ++_cppGen;
        var managed = ManagedMethod;
        var function = Function;
        _cpp.ShowMessage("decompiling...");
        try
        {
            var doc = await Task.Run(() =>
            {
                if (managed is { } method) return new CppWriter(program, decompiler) { ParameterRenames = _ws.VariableRenamesFor }.WriteMethod(method.Index);
                var builder = new SourceBuilder();
                builder.Line($"// {function.DisplayName}   0x{function.Addr:X}  {function.Size} bytes");
                decompiler.WriteNativeCpp(function, builder);
                return builder.Build();
            });
            if (generation == _cppGen) _cpp.SetDocument(doc);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            if (generation == _cppGen) _cpp.ShowMessage($"failed to decompile {function.DisplayName}: {exception.Message}");
        }
    }

    private void EnsurePseudo()
    {
        if (_pseudo is not null) return;
        _pseudo = new CodeView { Syntax = "C++" };
        FillPseudo();
    }

    private async void FillPseudo()
    {
        if (_pseudo is null) return;
        if (Function.IsPlt) { _pseudo.SetText($"{PseudoC.Banner}\n// PLT stub: jumps to the imported function through its GOT slot."); return; }
        if (Function.Size > Lifter.MaxFunctionBytes) { _pseudo.ShowMessage($"function too large to lift ({Function.Size} bytes)"); return; }
        int generation = ++_pseudoGen;
        var image = _ws.Image;
        var function = Function;
        _pseudo.ShowMessage("decompiling...");
        try
        {
            string text = await Task.Run(() => PseudoTextOf(image, function));
            if (generation == _pseudoGen) _pseudo.SetText(text);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            if (generation == _pseudoGen) _pseudo.ShowMessage($"failed to decompile {function.DisplayName}: {exception.Message}");
        }
    }

    private void EnsureAsm()
    {
        if (_asm is not null) return;
        _asm = new DisasmView(_ws, Function);
        _asm.AddressSelected += a => AddressSelected?.Invoke(a);
        _asm.TargetActivated += a => Navigate?.Invoke(a);
        _asm.ActionRequested += (act, row) => ActionRequested?.Invoke(act, row);
    }

    private void EnsureGraph()
    {
        if (_graph is not null) return;
        _graph = new CfgView(_ws, Function);
        _graph.Navigate += a => Navigate?.Invoke(a);
    }

    private static string PseudoTextOf(BinaryImage image, Function function)
    {
        var working = new Function
        {
            Addr = function.Addr,
            Size = function.Size,
            Name = function.Name,
            Demangled = function.Demangled,
            UserName = function.UserName,
            Note = function.Note,
        };
        var prep = Analyzer.Prepare(image, working);
        return prep.IsOk ? PseudoC.Generate(image, working) : prep.Error!;
    }

    private static string ShortName(string name)
    {
        int parts = 0;
        for (int i = name.Length - 1; i >= 0; i--)
        {
            if (name[i] == '.' && ++parts == 2) return name[(i + 1)..];
        }
        return name;
    }
}
