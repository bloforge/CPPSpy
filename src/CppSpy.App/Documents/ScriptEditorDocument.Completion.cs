using System.Windows;
using System.Windows.Input;
using CppSpy.App.Controls;
using CppSpy.Core.Scripting.Completion;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Rendering;
using Keys = System.Windows.Input.Key;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private readonly CompletionPopup _completion = new();
    private readonly SignaturePopup _signatures = new();
    private CompletionList? _list;
    private int _completionGeneration;
    private int _signatureGeneration;
    private int _signatureStart;

    private void InstallCompletion()
    {
        _completion.PlacementTarget = Editor.TextArea.TextView;
        _signatures.PlacementTarget = Editor.TextArea.TextView;
        _completion.Accepted += Accept;
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved();
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => ClosePopups();
        Editor.TextArea.LostKeyboardFocus += (_, _) => ClosePopups();
        Unloaded += (_, _) => ClosePopups();
    }

    private void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0) return;
        char typed = e.Text[^1];
        int before = Editor.CaretOffset - 2;
        if (typed == '.' || (_list is null && IsNameStart(typed) && (before < 0 || !IsWord(Editor.Document.GetCharAt(before))))) _ = CompleteAsync();
        if (typed is '(' or ')' or ',') _ = ShowSignaturesAsync();
    }

    private void OnCaretMoved()
    {
        Position.Text = $"line {Editor.TextArea.Caret.Line}, column {Editor.TextArea.Caret.Column}";
        if (_list is not null) Narrow();
        if (_signatures.IsOpen && (Editor.CaretOffset < _signatureStart || Editor.CaretOffset > Editor.Document.GetLineByOffset(_signatureStart).EndOffset)) CloseSignatures();
    }

    private bool HandlePopupKey(KeyEventArgs e)
    {
        if (e.Key == Keys.Escape && (_completion.IsOpen || _signatures.IsOpen || _fixes.IsOpen))
        {
            ClosePopups();
            return true;
        }
        if (!_completion.IsOpen || Keyboard.Modifiers != ModifierKeys.None) return false;
        if (e.Key == Keys.Enter && _list is { } list && _completion.Selected?.Text == Prefix(list))
        {
            CloseCompletion();
            return false;
        }
        return _completion.HandleKey(e.Key);
    }

    private async Task CompleteAsync()
    {
        if (_ws.Il2Cpp is not { } program) return;
        int generation = ++_completionGeneration;
        string text = Editor.Text;
        int offset = Editor.CaretOffset;
        var list = await Task.Run(() => ScriptCompletion.At(program, text, offset));
        if (generation != _completionGeneration || !Editor.TextArea.IsKeyboardFocusWithin) return;
        _list = list;
        Narrow();
    }

    private void Narrow()
    {
        if (_list is not { } list) return;
        if (Prefix(list) is not { } prefix || (prefix.Length == 0 && list.Length > 0 && !IsAfterDot(list.Start)))
        {
            CloseCompletion();
            return;
        }
        if (prefix.Length < list.Length)
        {
            CloseCompletion();
            _ = CompleteAsync();
            return;
        }
        var items = list.Matching(prefix);
        if (items.Count == 0 || (items.Count == 1 && items[0].Text == prefix)) _completion.IsOpen = false;
        else _completion.Show(items, PlaceOf(list.Start));
    }

    private string? Prefix(CompletionList list)
    {
        int caret = Editor.CaretOffset;
        if (caret < list.Start) return null;
        string prefix = Editor.Document.GetText(list.Start, caret - list.Start);
        return prefix.All(IsWord) ? prefix : null;
    }

    private void Accept(CompletionItem item)
    {
        if (_list is not { } list) return;
        int start = list.Start, end = Math.Max(start, Editor.CaretOffset);
        while (end < Editor.Document.TextLength && IsWord(Editor.Document.GetCharAt(end))) end++;
        CloseCompletion();
        Editor.Document.Replace(start, end - start, item.Text);
        Editor.CaretOffset = start + item.Text.Length;
        Editor.TextArea.Focus();
    }

    private async Task ShowSignaturesAsync()
    {
        if (_ws.Il2Cpp is not { } program) return;
        int generation = ++_signatureGeneration;
        string text = Editor.Text;
        int offset = Editor.CaretOffset;
        var signatures = await Task.Run(() => ScriptCompletion.SignaturesAt(program, text, offset));
        if (generation != _signatureGeneration || !Editor.TextArea.IsKeyboardFocusWithin) return;
        if (signatures is null || signatures.Start > Editor.Document.TextLength)
        {
            CloseSignatures();
            return;
        }
        _signatureStart = signatures.Start;
        _signatures.Show(signatures, PlaceOf(signatures.Start));
    }

    private Rect PlaceOf(int offset)
    {
        var view = Editor.TextArea.TextView;
        view.EnsureVisualLines();
        var position = new TextViewPosition(Editor.Document.GetLocation(offset));
        var top = view.GetVisualPosition(position, VisualYPosition.LineTop) - view.ScrollOffset;
        var bottom = view.GetVisualPosition(position, VisualYPosition.LineBottom) - view.ScrollOffset;
        return new Rect(top, bottom);
    }

    private void ClosePopups()
    {
        _fixes.IsOpen = false;
        CloseCompletion();
        CloseSignatures();
    }

    private void CloseCompletion()
    {
        _completionGeneration++;
        _list = null;
        _completion.IsOpen = false;
    }

    private void CloseSignatures()
    {
        _signatureGeneration++;
        _signatures.IsOpen = false;
    }

    private bool IsAfterDot(int offset) => offset > 0 && Editor.Document.GetCharAt(offset - 1) == '.';

    private static bool IsNameStart(char character) => char.IsLetter(character) || character == '_';

    private static bool IsWord(char character) => char.IsLetterOrDigit(character) || character == '_';
}
