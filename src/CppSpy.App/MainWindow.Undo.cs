using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.App;

public partial class MainWindow
{
    private readonly UndoStack _undoSteps = new();
    private Workspace? _undoOwner;

    private UndoStack UndoSteps()
    {
        if (!ReferenceEquals(_undoOwner, _ws))
        {
            _undoSteps.Clear();
            _undoOwner = _ws;
        }
        return _undoSteps;
    }

    private bool CanUndoEdit() => Keyboard.FocusedElement is not TextBoxBase && UndoSteps().CanUndo;

    private bool CanRedoEdit() => Keyboard.FocusedElement is not TextBoxBase && UndoSteps().CanRedo;

    private void UndoEdit()
    {
        string? label = UndoSteps().Undo();
        if (label is not null) StatusState.Text = $"undid {label}";
    }

    private void RedoEdit()
    {
        string? label = UndoSteps().Redo();
        if (label is not null) StatusState.Text = $"redid {label}";
    }

    private void ChangeComment(ulong address, string? text)
    {
        string? before = _ws?.Image.Comments.GetValueOrDefault(address);
        SetCommentNow(address, text);
        UndoSteps().Record("comment", () => SetCommentNow(address, before), () => SetCommentNow(address, text));
    }

    private void SetCommentNow(ulong address, string? text)
    {
        _ws?.SetComment(address, text);
        foreach (var document in FunctionDocuments) document.RefreshAnnotations();
    }

    private void ChangeName(Function function, string? name)
    {
        string? before = function.UserName;
        SetNameNow(function, name);
        UndoSteps().Record("rename", () => SetNameNow(function, before), () => SetNameNow(function, name));
    }

    private void SetNameNow(Function function, string? name)
    {
        _ws?.RenameFunction(function, name);
        if (_tabs.TryGetValue($"fn:{function.Addr:X}", out var tab) && tab.Content is FunctionDocument functionDoc) tab.Title.Text = functionDoc.Title;
        foreach (var document in FunctionDocuments) document.RefreshHeader();
        Sidebar.RefreshActive();
    }

    private bool ToggleBookmarkUndoable(ulong address, string label)
    {
        bool added = ToggleBookmarkNow(address, label);
        UndoSteps().Record("bookmark", () => ToggleBookmarkNow(address, label), () => ToggleBookmarkNow(address, label));
        return added;
    }

    private bool ToggleBookmarkNow(ulong address, string label)
    {
        bool added = _ws?.ToggleBookmark(address, label) ?? false;
        foreach (var document in FunctionDocuments) document.RefreshAnnotations();
        Sidebar.RefreshBinary();
        return added;
    }
}
