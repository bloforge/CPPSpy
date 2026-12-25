using CppSpy.App.Controls;
using CppSpy.Core.Scripting.Completion;

namespace CppSpy.App.Documents;

public partial class ScriptEditorDocument
{
    private BracketHighlight? _brackets;
    private int _bracketGeneration;

    private void InstallBrackets()
    {
        _brackets = new BracketHighlight(Editor.TextArea.TextView);
        Editor.TextArea.TextView.BackgroundRenderers.Add(_brackets);
        Editor.TextArea.Caret.PositionChanged += (_, _) => _ = MatchBracketAsync();
        Editor.Document.Changing += (_, _) => { _bracketGeneration++; _brackets.Show(null); };
    }

    private async Task MatchBracketAsync()
    {
        int generation = ++_bracketGeneration;
        string text = Editor.Text;
        int caret = Editor.CaretOffset;
        var pair = await Task.Run(() => BracketPair.At(text, caret));
        if (generation == _bracketGeneration) _brackets?.Show(pair);
    }
}
