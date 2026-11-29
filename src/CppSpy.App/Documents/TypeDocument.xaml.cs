using System.Windows;
using System.Windows.Controls;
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

    public TypeDocument(Workspace workspace, int typeDef)
    {
        InitializeComponent();
        _ws = workspace;
        TypeDef = typeDef;
        Code.TooltipProvider = r => RefInfo.Describe(_ws, r);
        Code.RefActivated += r => RefActivated?.Invoke(r);
        Code.CodeFontSize = 13;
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

    public double CodeFontSize { get => Code.CodeFontSize; set => Code.CodeFontSize = value; }

    public void RefreshContent() => Render();

    public void SetDialect(bool cpp)
    {
        CsBtn.IsChecked = !cpp;
        CppBtn.IsChecked = cpp;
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
        if (IsLoaded && !_loading) Render();
    }

    private void Render()
    {
        if (_ws.Il2Cpp is not { } program) { Code.ShowMessage("no IL2CPP metadata is attached"); return; }
        _loading = true;
        try
        {
            bool showBodies = BodyToggle.IsChecked == true;
            AnnotToggle.IsEnabled = !_showCpp;

            SourceDoc doc;
            if (_showCpp)
            {
                if (_ws.Decompiler is not { } decompiler) { Code.ShowMessage("no metadata is attached"); return; }
                var writer = new CppWriter(program, decompiler);
                if (showBodies) decompiler.BeginDocument(TimeSpan.FromSeconds(6));
                try { doc = writer.WriteType(TypeDef, includeBodies: showBodies); }
                finally { if (showBodies) decompiler.EndDocument(); }
            }
            else
            {
                var options = _ws.CSharpOptions;
                options.Annotations = AnnotToggle.IsChecked == true;
                var writer = new CSharpWriter(program, new CSharpOptions
                {
                    Annotations = options.Annotations,
                    ShowAccessorMethods = options.ShowAccessorMethods,
                    BodyWriter = showBodies ? options.BodyWriter : null,
                });
                if (showBodies) _ws.Decompiler?.BeginDocument(TimeSpan.FromSeconds(6));
                try { doc = writer.WriteType(TypeDef); }
                finally { if (showBodies) _ws.Decompiler?.EndDocument(); }
            }
            Code.SetDocument(doc);

            var type = program.Types[TypeDef];
            string image = type.ImageIndex >= 0 ? program.Images[type.ImageIndex].ShortName : "";
            Info.Text = $"{program.TypeName(TypeDef, full: true)}   ·   {image}";
            if (_pendingMethod is { } method) { _pendingMethod = null; ScrollToMethod(method); }
            if (_pendingField is { } field) { _pendingField = null; ScrollToField(field); }
        }
        finally { _loading = false; }
    }
}
