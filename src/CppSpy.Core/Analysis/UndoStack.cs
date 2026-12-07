namespace CppSpy.Core.Analysis;

public sealed class UndoStack
{
    public const int Limit = 100;

    private readonly List<Step> _undo = new();
    private readonly List<Step> _redo = new();

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public void Record(string label, Action undo, Action redo)
    {
        _undo.Add(new Step(label, undo, redo));
        _redo.Clear();
        if (_undo.Count > Limit) _undo.RemoveAt(0);
    }

    public string? Undo()
    {
        if (_undo.Count == 0) return null;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        step.Undo();
        _redo.Add(step);
        return step.Label;
    }

    public string? Redo()
    {
        if (_redo.Count == 0) return null;
        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        step.Redo();
        _undo.Add(step);
        return step.Label;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private sealed record Step(string Label, Action Undo, Action Redo);
}
