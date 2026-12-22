using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.App.Controls;
using CppSpy.Core.Scripting.Fixes;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private const int MaxFixedProblems = 15;
    private readonly FixPopup _fixes = new();
    private IReadOnlyList<ScriptProblem> _problems = Array.Empty<ScriptProblem>();
    private CancellationTokenSource? _fixSearch;
    private bool _current;

    private void InstallFixes()
    {
        _fixes.PlacementTarget = Editor.TextArea.TextView;
        _fixes.Picked += ApplyFix;
        Editor.TextChanged += (_, _) => StopFixes();
        Editor.TextArea.AddHandler(MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnEditorClick), handledEventsToo: true);
        Unloaded += (_, _) => _fixSearch?.Cancel();
    }

    private void StopFixes()
    {
        _current = false;
        _fixSearch?.Cancel();
        _fixes.IsOpen = false;
        FixAllBtn.Visibility = Visibility.Collapsed;
    }

    private async Task FindFixesAsync(string text, IReadOnlyList<ScriptProblem> problems, int generation)
    {
        StopFixes();
        _problems = problems;
        _current = true;
        if (_ws.Il2Cpp is not { } program) return;
        var image = _ws.Image;
        string? baseline = _baseline;
        var cancel = _fixSearch = new CancellationTokenSource();
        var (finder, prepared) = await Task.Run(() => (new ScriptFixes(program, image), ScriptFixes.Prepare(text, baseline)));
        int sure = 0;
        foreach (var problem in problems.Where(problem => problem.IsError).Take(MaxFixedProblems))
        {
            if (IsStale(generation) || cancel.IsCancellationRequested) return;
            try { problem.SetFixes(await Task.Run(() => finder.Find(prepared, problem.Diagnostic, cancel.Token))); }
            catch (OperationCanceledException) { return; }
            if (problem.HasFix && problem.Fixes[0].IsSure) sure++;
        }
        if (IsStale(generation) || cancel.IsCancellationRequested) return;
        foreach (var problem in problems.Skip(MaxFixedProblems)) problem.SetFixes(Array.Empty<ScriptFix>());
        FixAllBtn.Visibility = sure > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyFix(ScriptFix fix)
    {
        if (!_current) return;
        ClosePopups();
        Editor.Document.Replace(fix.Span.Start, fix.Span.Length, fix.Text);
        Editor.CaretOffset = fix.Span.Start + fix.Text.Length;
        Editor.TextArea.Focus();
        _timer.Stop();
        _ = CheckAsync();
    }

    private async Task FixAllAsync()
    {
        if (_ws.Il2Cpp is not { } program || _applying) return;
        var image = _ws.Image;
        string text = Editor.Text;
        string? baseline = _baseline;
        FixAllBtn.IsEnabled = false;
        SetStatus("fixing...", failed: false);
        var (repaired, count) = await Task.Run(() => new ScriptFixes(program, image).FixAll(text, baseline));
        FixAllBtn.IsEnabled = true;
        if (Editor.Text != text || count == 0) return;
        int caret = Editor.CaretOffset;
        Editor.Document.Replace(0, text.Length, repaired);
        Editor.CaretOffset = Math.Min(caret, repaired.Length);
        _timer.Stop();
        await CheckAsync();
    }

    private ScriptProblem? ProblemAt(int offset) =>
        _current ? _problems.FirstOrDefault(problem => problem.Span is { } span && offset >= span.Start && offset <= span.End) : null;

    private void ShowFixesAt(int offset)
    {
        if (ProblemAt(offset) is not { IsError: true, Span: { } span } problem) return;
        CloseCompletion();
        CloseSignatures();
        _fixes.Show(problem, PlaceOf(span.Start));
    }

    private void OnEditorClick(object sender, MouseButtonEventArgs e)
    {
        _fixes.IsOpen = false;
        if (Editor.SelectionLength > 0 || Keyboard.Modifiers != ModifierKeys.None) return;
        if (Editor.GetPositionFromPoint(e.GetPosition(Editor)) is { } place) ShowFixesAt(Editor.Document.GetOffset(place.Location));
    }

    private void OnFixClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScriptProblem { HasFix: true } problem }) ApplyFix(problem.Fixes[0]);
    }

    private void OnMoreFixesClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ScriptProblem problem } button) return;
        var menu = new ContextMenu { PlacementTarget = button };
        foreach (var fix in problem.Fixes)
        {
            var item = new MenuItem { Header = new TextBlock { Text = fix.Title } };
            item.Click += (_, _) => ApplyFix(fix);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private void OnFixAll(object sender, RoutedEventArgs e) => _ = FixAllAsync();
}
