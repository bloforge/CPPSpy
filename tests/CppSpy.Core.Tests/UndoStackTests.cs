using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class UndoStackTests
{
    [Fact]
    public void UndoOnAnEmptyStackDoesNothing()
    {
        var stack = new UndoStack();
        Assert.False(stack.CanUndo);
        Assert.Null(stack.Undo());
        Assert.Null(stack.Redo());
    }

    [Fact]
    public void UndoRunsTheUndoActionAndRedoRunsTheRedoAction()
    {
        var log = new List<string>();
        var stack = new UndoStack();
        stack.Record("rename", () => log.Add("undo"), () => log.Add("redo"));

        Assert.Equal("rename", stack.Undo());
        Assert.Equal(new[] { "undo" }, log);
        Assert.False(stack.CanUndo);
        Assert.True(stack.CanRedo);

        Assert.Equal("rename", stack.Redo());
        Assert.Equal(new[] { "undo", "redo" }, log);
        Assert.True(stack.CanUndo);
        Assert.False(stack.CanRedo);
    }

    [Fact]
    public void UndoesRunInReverseOrder()
    {
        var log = new List<string>();
        var stack = new UndoStack();
        stack.Record("first", () => log.Add("undo 1"), () => log.Add("redo 1"));
        stack.Record("second", () => log.Add("undo 2"), () => log.Add("redo 2"));

        Assert.Equal("second", stack.Undo());
        Assert.Equal("first", stack.Undo());
        Assert.Equal(new[] { "undo 2", "undo 1" }, log);
    }

    [Fact]
    public void RecordingAfterUndoDropsTheRedoSteps()
    {
        var stack = new UndoStack();
        stack.Record("comment", () => { }, () => { });
        stack.Undo();
        stack.Record("bookmark", () => { }, () => { });

        Assert.False(stack.CanRedo);
        Assert.Null(stack.Redo());
        Assert.Equal("bookmark", stack.Undo());
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void OnlyTheNewestLimitStepsAreKept()
    {
        var undone = new List<int>();
        var stack = new UndoStack();
        for (int i = 0; i < UndoStack.Limit + 5; i++)
        {
            int index = i;
            stack.Record("step", () => undone.Add(index), () => { });
        }

        int count = 0;
        while (stack.Undo() is not null) count++;

        Assert.Equal(UndoStack.Limit, count);
        Assert.Equal(UndoStack.Limit + 4, undone[0]);
        Assert.Equal(5, undone[^1]);
    }

    [Fact]
    public void ClearRemovesUndoAndRedoSteps()
    {
        var stack = new UndoStack();
        stack.Record("rename", () => { }, () => { });
        stack.Record("comment", () => { }, () => { });
        stack.Undo();
        stack.Clear();

        Assert.False(stack.CanUndo);
        Assert.False(stack.CanRedo);
    }
}
