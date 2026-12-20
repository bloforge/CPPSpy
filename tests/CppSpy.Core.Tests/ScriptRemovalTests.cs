using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class ScriptRemovalTests
{
    [Fact]
    public void NullNamesSelectEveryMethodExceptConstructors()
    {
        Assert.True(ScriptRemoval.Selects("Update", false, null));
        Assert.False(ScriptRemoval.Selects(".ctor", true, null));
    }

    [Fact]
    public void NamedSelectionTakesOnlyTheNamedMethods()
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { "Update", "OnDestroy" };

        Assert.True(ScriptRemoval.Selects("Update", false, names));
        Assert.True(ScriptRemoval.Selects("OnDestroy", false, names));
        Assert.False(ScriptRemoval.Selects("Start", false, names));
    }

    [Fact]
    public void ConstructorIsNeverSelectedEvenWhenNamed()
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { ".cctor" };

        Assert.False(ScriptRemoval.Selects(".cctor", true, names));
    }
}
