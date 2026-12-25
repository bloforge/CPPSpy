using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private const string OpenBrackets = "([{", CloseBrackets = ")]}";
    private readonly List<TextAnchor> _closers = new();

    private void InstallTyping()
    {
        Editor.TextArea.TextEntering += OnTextEntering;
        Editor.TextArea.TextEntered += (_, e) => { if (e.Text.Length == 1) CloseBracket(e.Text[0]); };
    }

    private void OnTextEntering(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length != 1 || !CloseBrackets.Contains(e.Text[0]) || Editor.SelectionLength > 0 || CloserAt(Editor.CaretOffset) is not { } closer) return;
        if (Editor.Document.GetCharAt(closer.Offset) != e.Text[0]) return;
        _closers.Remove(closer);
        Editor.CaretOffset++;
        e.Handled = true;
        if (_signatures.IsOpen) _ = ShowSignaturesAsync();
    }

    private void CloseBracket(char typed)
    {
        int open = OpenBrackets.IndexOf(typed), caret = Editor.CaretOffset;
        if (open < 0 || Editor.SelectionLength > 0 || !CanClose(caret)) return;
        Editor.Document.Insert(caret, CloseBrackets[open].ToString(), AnchorMovementType.BeforeInsertion);
        _closers.RemoveAll(anchor => anchor.IsDeleted);
        _closers.Add(Editor.Document.CreateAnchor(caret));
        Editor.CaretOffset = caret;
    }

    private bool CanClose(int caret)
    {
        var document = Editor.Document;
        if (caret < document.TextLength && document.GetCharAt(caret) is var next && !char.IsWhiteSpace(next) && !CloseBrackets.Contains(next) && next is not (';' or ',')) return false;
        var line = document.GetLineByOffset(caret);
        string before = document.GetText(line.Offset, caret - line.Offset);
        return before.Count(character => character == '"') % 2 == 0 && before.Count(character => character == '\'') % 2 == 0 && !before.Contains("//", StringComparison.Ordinal);
    }

    private TextAnchor? CloserAt(int offset) => _closers.FirstOrDefault(anchor => !anchor.IsDeleted && anchor.Offset == offset && offset < Editor.Document.TextLength);

    private bool RemovePair()
    {
        int caret = Editor.CaretOffset;
        if (Editor.SelectionLength > 0 || caret == 0 || CloserAt(caret) is not { } closer) return false;
        int open = OpenBrackets.IndexOf(Editor.Document.GetCharAt(caret - 1));
        if (open < 0 || CloseBrackets[open] != Editor.Document.GetCharAt(caret)) return false;
        _closers.Remove(closer);
        Editor.Document.Remove(caret - 1, 2);
        return true;
    }

    private bool OpenBlock()
    {
        int caret = Editor.CaretOffset;
        if (Editor.SelectionLength > 0 || caret == 0 || Editor.Document.GetCharAt(caret - 1) != '{' || CloserAt(caret) is null) return false;
        var document = Editor.Document;
        var line = document.GetLineByOffset(caret);
        string indent = TextUtilities.GetLeadingWhitespace(document, line) is { } space ? document.GetText(space) : "";
        string newline = TextUtilities.GetNewLineFromDocument(document, line.LineNumber);
        string inner = newline + indent + new string(' ', Editor.Options.IndentationSize);
        document.Insert(caret, inner + newline + indent);
        Editor.CaretOffset = caret + inner.Length;
        return true;
    }
}
