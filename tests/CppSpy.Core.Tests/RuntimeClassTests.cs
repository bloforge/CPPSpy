using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class RuntimeClassTests
{
    [Fact]
    public void HelperWithGuessedExtraArgumentsIsTheClassAndLosesThem()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var context = ForEachFixture.Context(function);
        context.Env.Slots[0x3C4F888] = (Il2CppProgram.UsageKind.TypeInfo, 7);
        var block = ForEachFixture.Block(function, 0x1000);
        var klass = ForEachFixture.Local("klass");
        var definition = new Assign(klass, ForEachFixture.Native(0x2000, new Const(0x3C4F888), new VarRef(ForEachFixture.Local("junk"))));
        klass.Def = definition;
        ForEachFixture.Add(block, definition);
        Assert.Equal(new ClassOf(7), Il2CppLowering.RuntimeClass(context, new VarRef(klass)));
        Assert.Equal(ForEachFixture.Native(0x2000, new Const(0x3C4F888)), definition.Value);
    }

    [Fact]
    public void HelperOnATypeSlotIsNotAClass()
    {
        var context = ForEachFixture.Context(new IrFunction { Addr = 0x1000 });
        context.Env.Slots[0x3C4F888] = (Il2CppProgram.UsageKind.Type, 7);
        Assert.Null(Il2CppLowering.RuntimeClass(context, ForEachFixture.Native(0x2000, new Const(0x3C4F888), new Const(1))));
    }

    [Fact]
    public void KnownClassIsKept()
    {
        var context = ForEachFixture.Context(new IrFunction { Addr = 0x1000 });
        Assert.Equal(new ClassOf(3), Il2CppLowering.RuntimeClass(context, new ClassOf(3)));
    }
}
