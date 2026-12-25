using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class StateMachineMatchTests
{
    private static IReadOnlyCollection<string> Fields(params string[] names) => names.ToHashSet(StringComparer.Ordinal);

    [Fact]
    public void OverloadIsMatchedByCapturedParameters()
    {
        var candidates = new[] { Fields("<>1__state", "<>2__current", "delay"), Fields("<>1__state", "<>2__current", "target", "speed") };
        Assert.Equal(1, MethodDecompiler.BestStateMachine(candidates, new[] { "target", "speed" }));
    }

    [Fact]
    public void FirstCandidateWinsWhenNothingMatches()
    {
        var candidates = new[] { Fields("<>1__state"), Fields("<>1__state") };
        Assert.Equal(0, MethodDecompiler.BestStateMachine(candidates, new[] { "missing" }));
    }
}
