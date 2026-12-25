using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CppSpy.App.Controls;
using CppSpy.App.Dialogs;
using CppSpy.App.Services;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Indentation.CSharp;
using ICSharpCode.AvalonEdit.Search;
using Keys = System.Windows.Input.Key;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument : UserControl, IDocumentView
{
    private readonly Workspace _ws;
    private readonly ScriptEdit _edit;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private int _checkGeneration;
    private string _recovered = "";
    private string? _baseline;
    private bool _errors;
    private const string ChangedText = "the text changed while it compiled, apply it again";
    private bool _applying;
    private string _applied = "";
    private readonly DiagnosticUnderline _underline;
    private readonly ChangedLineMargin _changed = new();
    private readonly FoldingManager _folding;

    public ScriptEditorDocument(Workspace workspace, ScriptEdit edit)
    {
        InitializeComponent();
        _ws = workspace;
        _edit = edit;
        Prompt.Text = edit.Prompt;
        Editor.FontSize = AppSettings.Shared.CodeFontSize;
        _timer.Tick += (_, _) => { _timer.Stop(); _ = CheckAsync(); };
        Editor.TextChanged += (_, _) => { _timer.Stop(); _timer.Start(); };
        Editor.PreviewKeyDown += OnEditorKeyDown;
        Editor.PreviewMouseWheel += OnWheel;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.TextArea.IndentationStrategy = new CSharpIndentationStrategy(Editor.Options);
        Editor.TextArea.SelectionCornerRadius = 1;
        _underline = new DiagnosticUnderline(Editor.TextArea.TextView, Editor.Document);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_underline);
        Editor.TextArea.TextView.MouseMove += OnEditorMouseMove;
        Editor.TextArea.LeftMargins.Add(_changed);
        _folding = FoldingManager.Install(Editor.TextArea);
        SearchPanel.Install(Editor);
        InstallCompletion();
        InstallFixes();
        InstallBrackets();
        InstallTyping();
        InstallInfo();
        Loaded += (_, _) => { ThemeBus.Changed -= ApplyTheme; ThemeBus.Changed += ApplyTheme; ApplyTheme(); };
        Unloaded += (_, _) => ThemeBus.Changed -= ApplyTheme;
        Loaded += (_, _) => { CodeFontBus.Changed -= ApplyFont; CodeFontBus.Changed += ApplyFont; };
        Unloaded += (_, _) => CodeFontBus.Changed -= ApplyFont;
        ApplyTheme();
        _ = LoadAsync();
    }

    public string Key => _edit.Key;
    public string Title => _edit.Title;
    public bool HasUnappliedChanges => Editor.Document.TextLength != _applied.Length || Editor.Text != _applied;

    public void RefreshContent()
    {
    }

    private async Task LoadAsync()
    {
        int generation = ++_checkGeneration;
        SetStatus("loading...", failed: false);
        var loaded = await _edit.Load();
        if (generation != _checkGeneration) return;
        if (!loaded.IsOk)
        {
            SetStatus(loaded.Error!, failed: true);
            return;
        }
        _recovered = loaded.Value!;
        _applied = _recovered;
        Editor.Text = _recovered;
        Editor.Document.UndoStack.ClearAll();
        Editor.ScrollToHome();
        await BaselineAsync();
        if (generation != _checkGeneration) return;
        _timer.Stop();
        await CheckAsync();
    }

    private async Task CheckAsync()
    {
        int generation = ++_checkGeneration;
        string text = Editor.Text;
        await ShowStructureAsync(text, generation);
        if (IsStale(generation)) return;
        if (text == _baseline)
        {
            ShowUnchanged();
            return;
        }
        var report = await CompileAsync(text);
        if (IsStale(generation)) return;
        ShowReport(text, report);
        await FindFixesAsync(text, Diagnostics.Items.OfType<ScriptProblem>().ToList(), generation);
    }

    private bool IsStale(int generation) => generation != _checkGeneration || _timer.IsEnabled;

    private async Task ShowStructureAsync(string text, int generation)
    {
        string original = _baseline ?? _recovered;
        var (folds, changed) = await Task.Run(() => (BraceFolds.Find(text), ChangedLines.Of(original, text)));
        if (IsStale(generation)) return;
        _folding.UpdateFoldings(folds.Select(fold => new NewFolding(fold.Start, fold.End)), -1);
        _changed.Show(changed);
    }

    private Task<Result<CompiledScript>> CompileAsync(string text)
    {
        if (_ws.Il2Cpp is not { } program) return Task.FromResult(Result<CompiledScript>.Fail("nothing is open"));
        var image = _ws.Image;
        var options = new ScriptCompileOptions { Recovered = _baseline };
        return Task.Run(() => ScriptCompiler.Compile(program, image, text, options));
    }

    private void ShowUnchanged()
    {
        Diagnostics.Items.Clear();
        _underline.Show([]);
        StopFixes();
        _problems = Array.Empty<ScriptProblem>();
        Diagnostics.Visibility = Visibility.Collapsed;
        _errors = false;
        SetStatus("no changes", failed: false);
    }

    private void ShowReport(string text, Result<CompiledScript> report)
    {
        Diagnostics.Items.Clear();
        _underline.Show([]);
        if (!report.IsOk)
        {
            _errors = true;
            Diagnostics.Visibility = Visibility.Collapsed;
            SetStatus(report.Error!, failed: true);
            return;
        }
        if (_baseline is not null && report.Value!.Methods.Count == 0 && report.Value.Diagnostics.Count == 0)
        {
            ShowUnchanged();
            return;
        }
        var source = new SourceText(text);
        var items = report.Value!.Diagnostics.OrderBy(diagnostic => diagnostic.Span.Start)
            .Select(diagnostic => new ScriptProblem(diagnostic, VisibleSpan.Of(text, diagnostic.Span), source.LineColumn(diagnostic.Span.Start).Line))
            .ToList();
        _underline.Show(items.Where(item => item.Span is not null)
            .Select(item => new DiagnosticMark { StartOffset = item.Span!.Value.Start, Length = item.Span.Value.Length, IsError = item.IsError, Message = item.Message }));
        foreach (var item in items) Diagnostics.Items.Add(item);
        Diagnostics.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        int errors = items.Count(item => item.IsError);
        int warnings = items.Count - errors;
        _errors = errors > 0;
        if (errors > 0) SetStatus($"{errors} error(s)", failed: true);
        else if (warnings > 0) SetStatus($"{warnings} warning(s), ready to apply", failed: false);
        else if (_baseline is not null) SetStatus($"{report.Value.Methods.Count} changed method(s) compile, ready to apply", failed: false);
        else SetStatus("compiles, ready to apply", failed: false);
    }

    private async Task ApplyAsync()
    {
        if (_applying) return;
        _applying = true;
        ApplyBtn.IsEnabled = false;
        try { await CompileAndApplyAsync(); }
        finally
        {
            _applying = false;
            ApplyBtn.IsEnabled = true;
        }
    }

    private async Task CompileAndApplyAsync()
    {
        _timer.Stop();
        string text = Editor.Text;
        int generation = ++_checkGeneration;
        var baseline = await BaselineAsync();
        if (IsStale(generation)) { SetStatus(ChangedText, failed: true); return; }
        if (!baseline.IsOk) { SetStatus(baseline.Error!, failed: true); return; }
        if (text != _baseline)
        {
            var report = await CompileAsync(text);
            if (IsStale(generation)) { SetStatus(ChangedText, failed: true); return; }
            await ShowStructureAsync(text, generation);
            if (IsStale(generation)) { SetStatus(ChangedText, failed: true); return; }
            ShowReport(text, report);
            if (_errors || !report.IsOk)
            {
                _ = FindFixesAsync(text, Diagnostics.Items.OfType<ScriptProblem>().ToList(), generation);
                return;
            }
        }
        SetStatus("applying...", failed: false);
        var result = await _edit.Apply(text, baseline.Value!);
        if (!result.IsOk) { SetStatus(result.Error!, failed: true); return; }
        _applied = text;
        SetStatus(result.Value!, failed: false);
    }

    private async Task<Result<string>> BaselineAsync()
    {
        if (_baseline is { } cached) return Result<string>.Ok(cached);
        if (_edit.Recover is not { } recover) return Result<string>.Ok("");
        var baseline = await recover();
        if (baseline.IsOk) _baseline = baseline.Value;
        return baseline;
    }

    private void OnApply(object sender, RoutedEventArgs e) => _ = ApplyAsync();

    private void OnReset(object sender, RoutedEventArgs e)
    {
        Editor.Document.Replace(0, Editor.Document.TextLength, _recovered);
        Editor.Focus();
    }

    private void OnEditorKeyDown(object sender, KeyEventArgs e)
    {
        bool control = Keyboard.Modifiers == ModifierKeys.Control;
        if (HandlePopupKey(e)) e.Handled = true;
        else if (e.Key == Keys.Back && Keyboard.Modifiers == ModifierKeys.None && RemovePair()) e.Handled = true;
        else if (e.Key == Keys.Enter && Keyboard.Modifiers == ModifierKeys.None && OpenBlock()) e.Handled = true;
        else if (e.Key == Keys.S && control) Handle(e, () => _ = ApplyAsync());
        else if (e.Key == Keys.G && control) Handle(e, GoToLine);
        else if (e.Key == Keys.Oem2 && control) Handle(e, ToggleComment);
        else if (e.Key == Keys.OemPeriod && control) Handle(e, () => ShowFixesAt(Editor.CaretOffset));
        else if (e.Key == Keys.F8) Handle(e, GoToNextError);
        else if (e.Key == Keys.D && control) Handle(e, DuplicateLines);
        else if (e.Key is Keys.Up or Keys.Down && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Handle(e, () => GoToUse(e.Key == Keys.Down));
        else if (e.Key == Keys.K && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Handle(e, DeleteLines);
        else if (e.Key == Keys.System && Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey is Keys.Up or Keys.Down) Handle(e, () => MoveLines(e.SystemKey == Keys.Up));
        else if (e.Key == Keys.Space && control) Handle(e, () => _ = CompleteAsync());
        else if (e.Key == Keys.Space && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift)) Handle(e, () => _ = ShowSignaturesAsync());
    }

    private static void Handle(KeyEventArgs e, Action action)
    {
        e.Handled = true;
        action();
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        Editor.FontSize = Math.Clamp(Editor.FontSize + (e.Delta > 0 ? 1 : -1), 8, 40);
        e.Handled = true;
    }

    private void OnEditorMouseMove(object sender, MouseEventArgs e)
    {
        var position = Editor.GetPositionFromPoint(e.GetPosition(Editor));
        Editor.TextArea.TextView.ToolTip = position is { } place ? HoverText(Editor.Document.GetOffset(place.Location)) : null;
    }

    private string? HoverText(int offset)
    {
        string? message = _underline.MessageAt(offset);
        return message is not null && ProblemAt(offset) is { HasFix: true } ? message + "\nclick to fix" : message;
    }

    private void GoToLine()
    {
        int lines = Editor.Document.LineCount;
        string? typed = InputDialog.Ask(Window.GetWindow(this), "Go to Line", $"line number (1 to {lines}):", "", null, value => CodeLine.Parse(value, lines).Error);
        if (typed is null || CodeLine.Parse(typed, lines) is not { IsOk: true, Value: { } line }) return;
        MoveTo(Editor.Document.GetLineByNumber(line).Offset);
    }

    private void GoToNextError()
    {
        if (_underline.Next(Editor.CaretOffset) is not { } mark) return;
        MoveTo(mark.StartOffset);
        SetStatus(mark.Message, failed: mark.IsError);
    }

    private void ToggleComment()
    {
        var document = Editor.Document;
        var (first, last) = SelectedLines();
        var lines = Enumerable.Range(first.LineNumber, last.LineNumber - first.LineNumber + 1).Select(document.GetLineByNumber).ToList();
        var toggled = LineComments.Toggle(lines.Select(line => document.GetText(line)).ToList());
        document.BeginUpdate();
        for (int i = lines.Count - 1; i >= 0; i--) document.Replace(lines[i], toggled[i]);
        document.EndUpdate();
    }

    private void MoveTo(int offset)
    {
        Editor.CaretOffset = offset;
        Editor.ScrollTo(Editor.TextArea.Caret.Line, Editor.TextArea.Caret.Column);
        Editor.Focus();
    }

    private void OnDiagnosticSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Diagnostics.SelectedItem is ScriptProblem { Span: { } span } && span.End <= Editor.Document.TextLength) MoveTo(span.Start);
    }

    private void SetStatus(string text, bool failed)
    {
        Status.Text = text;
        Status.SetResourceReference(TextBlock.ForegroundProperty, failed ? "CodeReturnBrush" : ThemePalette.TextKey);
    }

    private void ApplyFont() => Editor.FontSize = AppSettings.Shared.CodeFontSize;

    private void ApplyTheme()
    {
        var definition = HighlightingManager.Instance.GetDefinition("C#");
        var scheme = CodeColorSchemes.For(ThemeBus.IsDark);
        if (definition is not null)
        {
            CodeColorSchemes.Colorize(definition, scheme);
            Editor.SyntaxHighlighting = null;
            Editor.SyntaxHighlighting = definition;
        }
        Editor.Foreground = new SolidColorBrush(scheme.Text);
        Editor.LineNumbersForeground = new SolidColorBrush(scheme.LineNumber);
        Editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(scheme.CurrentLine);
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(Brushes.Transparent, 0);
        Editor.TextArea.TextView.Options.HighlightCurrentLine = true;
        Editor.TextArea.SelectionBrush = new SolidColorBrush(scheme.Selection);
        Editor.TextArea.SelectionForeground = null;
        Editor.TextArea.TextView.Redraw();
    }
}
