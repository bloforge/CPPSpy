using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CppSpy.App.Services;
using CppSpy.Core;

namespace CppSpy.App.Dialogs;

public partial class CodeEditorDialog : Window
{
    private static readonly Regex LineError = new(@"^line (\d+): ", RegexOptions.CultureInvariant);
    private readonly string _original;
    private readonly Func<string, Result<string>> _check;
    private readonly Func<string, Result<string>> _apply;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private int _errorLine;

    private CodeEditorDialog(string title, string prompt, string hint, string initial, string original,
        Func<string, Result<string>> check, Func<string, Result<string>> apply)
    {
        InitializeComponent();
        Title = title;
        Prompt.Text = prompt;
        Hint.Text = hint;
        _original = original;
        _check = check;
        _apply = apply;
        Editor.Text = initial;
        Editor.Document.UndoStack.ClearAll();
        if (TryFindResource(ThemePalette.SelectionKey) is Brush selection) Editor.TextArea.SelectionBrush = selection;
        _timer.Tick += (_, _) => { _timer.Stop(); Check(); };
        Editor.TextChanged += (_, _) => { _timer.Stop(); _timer.Start(); };
        Loaded += (_, _) => Editor.Focus();
        Check();
    }

    public static bool Edit(Window owner, string title, string prompt, string hint, string initial, string original,
        Func<string, Result<string>> check, Func<string, Result<string>> apply)
    {
        var dialog = new CodeEditorDialog(title, prompt, hint, initial, original, check, apply) { Owner = owner };
        return dialog.ShowDialog() == true;
    }

    private void Check()
    {
        var result = _check(Editor.Text);
        if (result.IsOk) ShowStatus(result.Value!, failed: false, applyEnabled: true);
        else ShowStatus(result.Error!, failed: true, applyEnabled: false);
    }

    private static int LineOf(string message) =>
        LineError.Match(message) is { Success: true } match ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;

    private void ShowStatus(string text, bool failed, bool applyEnabled)
    {
        Status.Text = text;
        Status.SetResourceReference(TextBlock.ForegroundProperty, failed ? "CodeReturnBrush" : ThemePalette.TextKey);
        _errorLine = failed ? LineOf(text) : 0;
        Status.Cursor = _errorLine > 0 ? Cursors.Hand : Cursors.Arrow;
        ApplyButton.IsEnabled = applyEnabled;
    }

    private void OnStatusClick(object sender, MouseButtonEventArgs e)
    {
        if (_errorLine <= 0 || _errorLine > Editor.Document.LineCount) return;
        var line = Editor.Document.GetLineByNumber(_errorLine);
        Editor.CaretOffset = line.Offset;
        Editor.ScrollTo(_errorLine, 0);
        Editor.Focus();
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        Editor.Document.Replace(0, Editor.Document.TextLength, _original);
        Editor.Focus();
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var result = _apply(Editor.Text);
        if (!result.IsOk) { ShowStatus(result.Error!, failed: true, applyEnabled: true); return; }
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
