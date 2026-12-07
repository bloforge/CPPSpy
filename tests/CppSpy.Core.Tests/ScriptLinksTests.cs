using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class ScriptLinksTests
{
    [Fact]
    public void ScriptOfStripsGenericArityAndDllSuffix()
    {
        var script = ScriptLinks.ScriptOf("List`1", "System.Collections.Generic", "mscorlib.dll");

        Assert.Equal(new MonoScriptInfo("List", "System.Collections.Generic", "mscorlib"), script);
    }

    [Theory]
    [InlineData("Player", "Game", "Assembly-CSharp.dll", "Player", "Game", "Assembly-CSharp", true)]
    [InlineData("Player", "Game", "Assembly-CSharp", "Player", "Game", "assembly-csharp.DLL", true)]
    [InlineData("Player", "Game", "Assembly-CSharp", "Player", "Other", "Assembly-CSharp", false)]
    [InlineData("Player", "Game", "Assembly-CSharp", "Enemy", "Game", "Assembly-CSharp", false)]
    [InlineData("Player", "Game", "Assembly-CSharp", "Player", "Game", "Assembly-Other", false)]
    [InlineData("Player", "Game", "Assembly-CSharp", "player", "Game", "Assembly-CSharp", false)]
    public void SameScriptNeedsExactClassNamespaceAndAssembly(string leftName, string leftNamespace, string leftAssembly, string rightName, string rightNamespace, string rightAssembly, bool expected)
    {
        var left = new MonoScriptInfo(leftName, leftNamespace, leftAssembly);
        var right = new MonoScriptInfo(rightName, rightNamespace, rightAssembly);

        Assert.Equal(expected, ScriptLinks.SameScript(left, right));
    }
}
