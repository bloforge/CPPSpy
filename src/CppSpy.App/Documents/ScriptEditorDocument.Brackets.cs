using CppSpy.App.Controls;
using CppSpy.Core.Scripting.Completion;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private BracketHighlight? _brackets;
    private NameUseHighlight? _uses;
    private int _bracketGeneration;

    private void InstallBrackets()
    {
        _brackets = new BracketHighlight(Editor.TextArea.TextView);
        _uses = new NameUseHighlight(Editor.TextArea.TextView);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_uses);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_brackets);
        Editor.TextArea.Caret.PositionChanged += (_, _) => _ = MatchBracketAsync();
        Editor.Document.Changing += (_, _) => { _bracketGeneration++; _brackets.Show(null); _uses.Show([]); };
    }

    private async Task MatchBracketAsync()
    {
        int generation = ++_bracketGeneration;
        string text = Editor.Text;
        int caret = Editor.CaretOffset;
        var (pair, uses) = await Task.Run(() => (BracketPair.At(text, caret), NameUses.At(text, caret)));
        if (generation != _bracketGeneration) return;
        _brackets?.Show(pair);
        _uses?.Show(uses);
    }

    private void GoToUse(bool next)
    {
        if (_uses is not { Uses: { Count: > 1 } uses }) return;
        int caret = Editor.CaretOffset;
        int current = uses.ToList().FindIndex(use => use.Start <= caret && caret <= use.Start + use.Length);
        if (current < 0) return;
        var (start, length) = uses[(current + (next ? 1 : uses.Count - 1)) % uses.Count];
        MoveTo(start + Math.Min(caret - uses[current].Start, length));
    }
}
