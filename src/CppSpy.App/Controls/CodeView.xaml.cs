using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CppSpy.App.Services;
using CppSpy.Core.Il2Cpp;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Search;

namespace CppSpy.App.Controls;

public partial class CodeView : UserControl
{
    private SourceDoc? _doc;
    private CodeRef? _hover;
    private FoldingManager? _folding;
    private readonly RefColorizer _colorizer;
    private string _language = "C#";

    public CodeView()
    {
        InitializeComponent();
        _colorizer = new RefColorizer(this);
        Editor.TextArea.TextView.LineTransformers.Add(_colorizer);
        Editor.TextArea.SelectionCornerRadius = 1;
        SearchPanel.Install(Editor);

        Editor.PreviewMouseWheel += OnWheel;
        Editor.TextArea.TextView.MouseMove += OnMouseMove;
        Editor.TextArea.TextView.MouseLeave += (_, _) => SetHover(null);
        Editor.TextArea.PreviewMouseLeftButtonDown += OnMouseDown;
        Editor.TextArea.PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += (_, e) => { if (e.Key is Key.LeftCtrl or Key.RightCtrl) SetHover(null); };

        ThemeBus.Changed += ApplyTheme;
        Unloaded += (_, _) => ThemeBus.Changed -= ApplyTheme;
        Loaded += (_, _) => ApplyTheme();
    }

    public event Action<CodeRef>? RefActivated;

    public Func<CodeRef, string?>? TooltipProvider { get; set; }

    public SourceDoc? Document => _doc;
    public string Text => Editor.Text;
    public double CodeFontSize { get => Editor.FontSize; set => Editor.FontSize = Math.Clamp(value, 8, 40); }

    public string Syntax
    {
        get => _language;
        set { _language = value; ApplyHighlighting(); }
    }

    public void SetDocument(SourceDoc document)
    {
        _doc = document;
        Overlay.Visibility = Visibility.Collapsed;
        Editor.Document = new TextDocument(document.Text);
        InstallFolding();
        Editor.ScrollToHome();
    }

    public void SetText(string text)
    {
        _doc = null;
        Overlay.Visibility = Visibility.Collapsed;
        Editor.Document = new TextDocument(text);
        InstallFolding();
        Editor.ScrollToHome();
    }

    public void ShowMessage(string message)
    {
        _doc = null;
        Editor.Document = new TextDocument();
        Overlay.Text = message;
        Overlay.Visibility = Visibility.Visible;
    }

    public void ScrollToOffset(int offset, bool select = true)
    {
        offset = Math.Clamp(offset, 0, Editor.Document.TextLength);
        var line = Editor.Document.GetLineByOffset(offset);
        Editor.TextArea.Caret.Offset = line.Offset;
        Editor.ScrollTo(line.LineNumber, 0);

        Editor.ScrollToVerticalOffset(Math.Max(0, Editor.TextArea.TextView.GetVisualTopByDocumentLine(line.LineNumber) - ActualHeight / 3));
        if (select) Editor.Select(line.Offset, line.Length);
    }

    private CodeRef? RefAtMouse(MouseEventArgs e)
    {
        if (_doc is null) return null;
        var pos = Editor.GetPositionFromPoint(e.GetPosition(Editor));
        if (pos is null) return null;
        int offset = Editor.Document.GetOffset(pos.Value.Location);
        return _doc.RefAt(offset);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var reference = RefAtMouse(e);
        bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        SetHover(control ? reference : null);
        Editor.TextArea.TextView.Cursor = control && reference is not null ? Cursors.Hand : Cursors.IBeam;
        Editor.TextArea.TextView.ToolTip = reference is { } hoveredReference ? TooltipProvider?.Invoke(hoveredReference) : null;
    }

    private void SetHover(CodeRef? reference)
    {
        if (_hover.Equals(reference)) return;
        _hover = reference;
        Editor.TextArea.TextView.Redraw();
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (RefAtMouse(e) is { } reference)
        {
            e.Handled = true;
            RefActivated?.Invoke(reference);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F12 && _doc?.RefAt(Editor.CaretOffset) is { } reference)
        {
            e.Handled = true;
            RefActivated?.Invoke(reference);
        }
        else if (e.Key == Key.OemPlus && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { CodeFontSize += 1; e.Handled = true; }
        else if (e.Key == Key.OemMinus && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { CodeFontSize -= 1; e.Handled = true; }
        else if (e.Key == Key.D0 && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { CodeFontSize = 13; e.Handled = true; }
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        CodeFontSize += e.Delta > 0 ? 1 : -1;
        e.Handled = true;
    }

    private void InstallFolding()
    {
        if (_folding is not null) FoldingManager.Uninstall(_folding);
        _folding = FoldingManager.Install(Editor.TextArea);
        _folding.UpdateFoldings(BraceFolds(Editor.Document), -1);
    }

    private static IEnumerable<NewFolding> BraceFolds(TextDocument document)
    {
        var folds = new List<NewFolding>();
        var stack = new Stack<int>();
        string text = document.Text;
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (character == '"') { i = SkipString(text, i); continue; }
            if (character == '/' && i + 1 < text.Length && text[i + 1] == '/') { while (i < text.Length && text[i] != '\n') i++; continue; }
            if (character == '{') stack.Push(i);
            else if (character == '}' && stack.Count > 0)
            {
                int start = stack.Pop();
                if (document.GetLineByOffset(start).LineNumber != document.GetLineByOffset(i).LineNumber)
                    folds.Add(new NewFolding(start, i + 1));
            }
        }
        folds.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
        return folds;
    }

    private static int SkipString(string text, int i)
    {
        for (i++; i < text.Length && text[i] != '\n'; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i;
        }
        return i;
    }

    private void ApplyTheme()
    {
        ApplyHighlighting();
        Editor.Foreground = ThemeBus.IsDark ? new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xDC)) : new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
        Editor.LineNumbersForeground = new SolidColorBrush(ThemeBus.IsDark ? Color.FromRgb(0x85, 0x85, 0x85) : Color.FromRgb(0x23, 0x78, 0x93));
        Editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(ThemeBus.IsDark ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        Editor.TextArea.TextView.Options.HighlightCurrentLine = true;
        Editor.TextArea.SelectionBrush = new SolidColorBrush(ThemeBus.IsDark ? Color.FromArgb(0x70, 0x26, 0x4F, 0x78) : Color.FromArgb(0x70, 0xAD, 0xD6, 0xFF));
        Editor.TextArea.SelectionForeground = null;
        Editor.TextArea.TextView.Redraw();
    }

    private static readonly string[] KeywordColors =
    {
        "ValueTypeKeywords", "ReferenceTypeKeywords", "Keywords", "GotoKeywords", "ContextKeywords", "ExceptionKeywords", "CheckedKeyword",
        "UnsafeKeywords", "OperatorKeywords", "ParameterModifiers", "Modifiers", "Visibility", "NamespaceKeywords", "GetSetAddRemove",
        "TrueFalse", "TypeKeywords", "ThisOrBaseReference", "NullOrValueKeywords",
    };

    private void ApplyHighlighting()
    {
        var definition = HighlightingManager.Instance.GetDefinition(_language);
        if (definition is null) return;
        if (ThemeBus.IsDark)
        {
            Recolor(definition, "Comment", 0x6A, 0x99, 0x55); Recolor(definition, "String", 0xCE, 0x91, 0x78); Recolor(definition, "Char", 0xCE, 0x91, 0x78);
            Recolor(definition, "Preprocessor", 0x9B, 0x9B, 0x9B); Recolor(definition, "Punctuation", 0xDC, 0xDC, 0xDC); Recolor(definition, "NumberLiteral", 0xB5, 0xCE, 0xA8);
            foreach (var name in KeywordColors)
                Recolor(definition, name, 0x56, 0x9C, 0xD6);
            Recolor(definition, "MethodCall", 0xDC, 0xDC, 0xAA);
        }
        else
        {
            Recolor(definition, "Comment", 0x00, 0x80, 0x00); Recolor(definition, "String", 0xA3, 0x15, 0x15); Recolor(definition, "Char", 0xA3, 0x15, 0x15);
            Recolor(definition, "Preprocessor", 0x80, 0x80, 0x80); Recolor(definition, "Punctuation", 0x1E, 0x1E, 0x1E); Recolor(definition, "NumberLiteral", 0x09, 0x86, 0x58);
            foreach (var name in KeywordColors)
                Recolor(definition, name, 0x00, 0x00, 0xFF);
            Recolor(definition, "MethodCall", 0x74, 0x53, 0x1F);
        }
        Editor.SyntaxHighlighting = null;
        Editor.SyntaxHighlighting = definition;
    }

    private static void Recolor(IHighlightingDefinition definition, string name, byte red, byte green, byte blue)
    {
        if (definition.GetNamedColor(name) is { } color) color.Foreground = new SimpleHighlightingBrush(Color.FromRgb(red, green, blue));
    }

    private sealed class RefColorizer : DocumentColorizingTransformer
    {
        private readonly CodeView _owner;
        public RefColorizer(CodeView owner) => _owner = owner;

        protected override void ColorizeLine(DocumentLine line)
        {
            var document = _owner._doc;
            if (document is null) return;
            var refs = document.Refs;
            int low = 0, high = refs.Count - 1, first = refs.Count;
            while (low <= high)
            {
                int mid = (low + high) >>> 1;
                if (refs[mid].Start + refs[mid].Length > line.Offset) { first = mid; high = mid - 1; } else low = mid + 1;
            }
            for (int i = first; i < refs.Count && refs[i].Start < line.EndOffset; i++)
            {
                var reference = refs[i];
                int start = Math.Max(reference.Start, line.Offset), end = Math.Min(reference.Start + reference.Length, line.EndOffset);
                if (end <= start) continue;
                bool hovered = _owner._hover == reference;
                var brush = RefBrush(reference.Kind);
                ChangeLinePart(start, end, element =>
                {
                    element.TextRunProperties.SetForegroundBrush(brush);
                    if (hovered) element.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
                });
            }
        }

        private static Brush RefBrush(RefKind kind) => ThemeBus.IsDark
            ? kind switch
            {
                RefKind.Type => Palette.DarkType,
                RefKind.Method or RefKind.GenericMethod => Palette.DarkMethod,
                RefKind.Field or RefKind.Property => Palette.DarkField,
                RefKind.Event => Palette.DarkEvent,
                _ => Palette.DarkAddress,
            }
            : kind switch
            {
                RefKind.Type => Palette.LightType,
                RefKind.Method or RefKind.GenericMethod => Palette.LightMethod,
                RefKind.Field or RefKind.Property => Palette.LightField,
                RefKind.Event => Palette.LightEvent,
                _ => Palette.LightAddress,
            };
    }

    private static class Palette
    {
        private static Brush Solid(byte red, byte green, byte blue) { var brush = new SolidColorBrush(Color.FromRgb(red, green, blue)); brush.Freeze(); return brush; }
        public static readonly Brush DarkType = Solid(0x4E, 0xC9, 0xB0), DarkMethod = Solid(0xDC, 0xDC, 0xAA), DarkField = Solid(0x9C, 0xDC, 0xFE),
            DarkEvent = Solid(0xC5, 0x86, 0xC0), DarkAddress = Solid(0xB5, 0xCE, 0xA8);
        public static readonly Brush LightType = Solid(0x26, 0x7F, 0x99), LightMethod = Solid(0x79, 0x5E, 0x26), LightField = Solid(0x00, 0x10, 0x80),
            LightEvent = Solid(0xAF, 0x00, 0xDB), LightAddress = Solid(0x09, 0x86, 0x58);
    }
}
