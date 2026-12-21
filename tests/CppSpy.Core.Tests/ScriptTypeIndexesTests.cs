using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptTypeIndexesTests
{
    private static readonly IReadOnlyDictionary<string, int> NoNewClasses = new Dictionary<string, int>();

    [Fact]
    public void APrimitiveResolvesToItsIl2CppTypeEntry()
    {
        var fixture = new BindingFixture();
        var indexes = new ScriptTypeIndexes(fixture.Build());

        Assert.Equal(fixture.Int, indexes.Find(CsTypes.Int, NoNewClasses).Value);
    }

    [Fact]
    public void AGameClassResolvesToItsByValueEntry()
    {
        var fixture = new BindingFixture();
        var indexes = new ScriptTypeIndexes(fixture.Build());
        var player = new CsType(CsTypeKind.Class, "Game.Player", fixture.Player, null, null);

        Assert.Equal(fixture.ClassOf(fixture.Player), indexes.Find(player, NoNewClasses).Value);
    }

    [Fact]
    public void ANewClassResolvesToTheIndexGivenForItsName()
    {
        var indexes = new ScriptTypeIndexes(new BindingFixture().Build());
        var added = new CsType(CsTypeKind.Class, "Mods.Helper", -1, null, null);

        Assert.Equal(77, indexes.Find(added, new Dictionary<string, int> { ["Mods.Helper"] = 77 }).Value);
    }

    [Fact]
    public void ATypeWithNoEntryIsRefused()
    {
        var indexes = new ScriptTypeIndexes(new BindingFixture().Build());

        var found = indexes.Find(new CsType(CsTypeKind.Class, "Missing", -1, null, null), NoNewClasses);

        Assert.False(found.IsOk);
    }
}
