using CppSpy.Core.Scripting.Completion;

namespace CppSpy.Core.Tests;

public class SignatureTextTests
{
    [Theory]
    [InlineData("void Heal(int amount, string why)", 0, "int amount")]
    [InlineData("void Heal(int amount, string why)", 1, "string why")]
    [InlineData("void Add(Dictionary<int, string> map, int[] keys)", 1, "int[] keys")]
    [InlineData("void Heal(int amount)", 1, "")]
    [InlineData("void Stop()", 0, "")]
    public void The_current_parameter_is_split_out(string signature, int argument, string current)
    {
        var parts = SignatureText.Split(signature, argument);

        Assert.Equal(current, parts.Current);
        Assert.Equal(signature, parts.Before + parts.Current + parts.After);
    }
}
