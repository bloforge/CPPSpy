using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using CppSpy.App.Services;
using CppSpy.Core;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Documents;

public partial class TypeDocument : UserControl, IDocumentView
{
    private static bool _showBodies = true;
    private static bool _showAnnotations;
    private static bool _showCpp;

    private readonly Workspace _ws;
    private bool _loading;
    private CodeAnchor? _dialectAnchor;

    public TypeDocument(Workspace workspace, int typeDef)
    {
        InitializeComponent();
        _ws = workspace;
        TypeDef = typeDef;
        Code.TooltipProvider = r => RefInfo.Describe(_ws, r);
        Code.RefActivated += r => RefActivated?.Invoke(r);
        Code.VariableRenameRequested += (r, names) => VariableRenameRequested?.Invoke(r, names);
        Code.CodeFontSize = AppSettings.Shared.CodeFontSize;
        BodyToggle.IsChecked = _showBodies;
        AnnotToggle.IsChecked = _showAnnotations;
        CsBtn.IsChecked = !_showCpp;
        CppBtn.IsChecked = _showCpp;
        Render();
    }

    public int TypeDef { get; }
    public string Key => $"type:{TypeDef}";
    public string Title => _ws.Il2Cpp!.TypeName(TypeDef, full: false);

    public event Action<CodeRef>? RefActivated;
    public event Action<CodeRef, IReadOnlyList<string>>? VariableRenameRequested;

    public double CodeFontSize { get => Code.CodeFontSize; set => Code.CodeFontSize = value; }

    public void RefreshContent() => Render();

    public void SetDialect(bool cpp)
    {
        _loading = true;
        CsBtn.IsChecked = !cpp;
        CppBtn.IsChecked = cpp;
        _loading = false;
        _showCpp = cpp;
        Render();
    }

    private int? _pendingMethod, _pendingField;

    public void ScrollToMethod(int methodIndex)
    {
        if (Code.Document?.MethodAnchors.TryGetValue(methodIndex, out int offset) == true) Code.ScrollToOffset(offset);
        else _pendingMethod = methodIndex;
    }

    public void ScrollToField(int fieldIndex)
    {
        if (Code.Document?.FieldAnchors.TryGetValue(fieldIndex, out int offset) == true) Code.ScrollToOffset(offset);
        else _pendingField = fieldIndex;
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        _showBodies = BodyToggle.IsChecked == true;
        _showAnnotations = AnnotToggle.IsChecked == true;
        if (IsLoaded && !_loading) Render();
    }

    private void OnDialectChanged(object sender, RoutedEventArgs e)
    {
        bool toCpp = sender == CppBtn;
        CsBtn.IsChecked = !toCpp;
        CppBtn.IsChecked = toCpp;
        _showCpp = toCpp;
        if (!IsLoaded || _loading) return;
        _dialectAnchor = Code.CaptureAnchor();
        Render();
    }

    private void OnDialectUnchecked(object sender, RoutedEventArgs e)
    {
        if (_loading || CsBtn.IsChecked == true || CppBtn.IsChecked == true) return;
        _loading = true;
        ((ToggleButton)sender).IsChecked = true;
        _loading = false;
    }

    private int _generation;
    private CancellationTokenSource? _cancel;

    private void Render() => _ = RenderAsync();

    private async Task RenderAsync()
    {
        if (_ws.Il2Cpp is not { } program) { Code.ShowMessage("no IL2CPP metadata is attached"); return; }
        bool showBodies = BodyToggle.IsChecked == true;
        bool cpp = _showCpp;
        AnnotToggle.IsEnabled = !cpp;
        var decompiler = _ws.Decompiler;
        if (cpp && decompiler is null) { Code.ShowMessage("no metadata is attached"); return; }
        var options = _ws.CSharpOptions;
        options.Annotations = AnnotToggle.IsChecked == true;
        var csharp = new CSharpOptions
        {
            Annotations = options.Annotations,
            ShowAccessorMethods = options.ShowAccessorMethods,
            BodyWriter = showBodies ? options.BodyWriter : null,
            ParameterRenames = _ws.VariableRenamesFor,
        };
        int generation = ++_generation;
        _cancel?.Cancel();
        var cancel = _cancel = new CancellationTokenSource();
        var token = cancel.Token;
        if (showBodies) Code.ShowMessage($"decompiling {Title}...");
        try
        {
            var doc = await Task.Run(() =>
            {
                if (showBodies) decompiler?.BeginDocument(TimeSpan.FromSeconds(6), cancellationToken: token);
                try
                {
                    if (showBodies) decompiler?.Prepare(TypeDef);
                    return cpp ? new CppWriter(program, decompiler!) { ParameterRenames = _ws.VariableRenamesFor }.WriteType(TypeDef, includeBodies: showBodies) : new CSharpWriter(program, csharp).WriteType(TypeDef);
                }
                finally { if (showBodies) decompiler?.EndDocument(); }
            }, token);
            if (generation != _generation) return;
            _loading = true;
            try
            {
                Code.SetDocument(doc);
                if (_dialectAnchor is { } dialectAnchor) { _dialectAnchor = null; Code.RestoreAnchor(dialectAnchor); }
                var type = program.Types[TypeDef];
                string image = type.ImageIndex >= 0 ? program.Images[type.ImageIndex].ShortName : "";
                Info.Text = $"{program.TypeName(TypeDef, full: true)}   ·   {image}";
                if (_pendingMethod is { } method) { _pendingMethod = null; ScrollToMethod(method); }
                if (_pendingField is { } field) { _pendingField = null; ScrollToField(field); }
            }
            finally { _loading = false; }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            if (generation == _generation) Code.ShowMessage($"failed to decompile {Title}: {exception.Message}");
        }
    }
}
