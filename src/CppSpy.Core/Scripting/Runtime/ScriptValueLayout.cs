namespace CppSpy.Core.Scripting.Runtime;

public sealed record ScriptValueLayout(int Size, int Alignment, bool IsKnown)
{
    public int HomogeneousCount { get; init; }

    public int HomogeneousSize { get; init; }
}
