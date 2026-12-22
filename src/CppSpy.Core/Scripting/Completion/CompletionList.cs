namespace CppSpy.Core.Scripting.Completion;

public sealed record CompletionList(int Start, int Length, IReadOnlyList<CompletionItem> Items)
{
    public static CompletionList Empty(int offset) => new(offset, 0, Array.Empty<CompletionItem>());
}
