using ICSharpCode.AvalonEdit.Document;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private (DocumentLine First, DocumentLine Last) SelectedLines()
    {
        var document = Editor.Document;
        int end = Editor.SelectionStart + Editor.SelectionLength;
        var first = document.GetLineByOffset(Editor.SelectionStart);
        var last = document.GetLineByOffset(end);
        if (last.LineNumber > first.LineNumber && last.Offset == end) last = last.PreviousLine;
        return (first, last);
    }

    private void DuplicateLines()
    {
        var (first, last) = SelectedLines();
        var document = Editor.Document;
        string block = document.GetText(first.Offset, last.EndOffset - first.Offset);
        int caret = Editor.CaretOffset - first.Offset, selection = Editor.SelectionLength;
        string newline = TextUtilities.GetNewLineFromDocument(document, first.LineNumber);
        int start = last.EndOffset + newline.Length;
        document.Insert(last.EndOffset, newline + block);
        Editor.CaretOffset = start + Math.Min(caret, block.Length);
        if (selection > 0) Editor.Select(start, block.Length);
    }

    private void DeleteLines()
    {
        var (first, last) = SelectedLines();
        var document = Editor.Document;
        int start = first.Offset, end = last.NextLine?.Offset ?? last.EndOffset;
        if (last.NextLine is null && first.PreviousLine is { } previous) start = previous.EndOffset;
        document.Remove(start, end - start);
    }

    private void MoveLines(bool up)
    {
        var (first, last) = SelectedLines();
        var neighbour = up ? first.PreviousLine : last.NextLine;
        if (neighbour is null) return;
        var document = Editor.Document;
        string block = document.GetText(first.Offset, last.EndOffset - first.Offset);
        string other = document.GetText(neighbour.Offset, neighbour.Length);
        string newline = document.GetText(up ? neighbour.EndOffset : last.EndOffset, up ? neighbour.DelimiterLength : last.DelimiterLength);
        int start = up ? neighbour.Offset : first.Offset, end = up ? last.EndOffset : neighbour.EndOffset;
        int caret = Editor.CaretOffset - first.Offset, selection = Editor.SelectionLength;
        document.Replace(start, end - start, up ? block + newline + other : other + newline + block);
        int moved = up ? start : start + other.Length + newline.Length;
        Editor.CaretOffset = moved + Math.Min(caret, block.Length);
        if (selection > 0) Editor.Select(moved, block.Length);
    }
}
