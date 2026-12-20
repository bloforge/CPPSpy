using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ClassArgumentTests
{
    [Fact]
    public void HelperCallOnATypeInfoSlotIsTheClassOfThatType()
    {
        var context = ForEachFixture.Context(new IrFunction { Addr = 0x1000 });
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.TypeInfo, 7);
        var helper = ForEachFixture.Native(0x2000, new Const(0x6393730));
        Assert.Equal(new ClassOf(7), Il2CppLowering.ClassArgument(context, helper));
    }

    [Fact]
    public void HelperCallOnATypeSlotIsNotAClassReference()
    {
        var context = ForEachFixture.Context(new IrFunction { Addr = 0x1000 });
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.Type, 7);
        var helper = ForEachFixture.Native(0x2000, new Const(0x6393730));
        Assert.Equal(helper, Il2CppLowering.ClassArgument(context, helper));
    }

    [Fact]
    public void HelperCallOnAnUnknownAddressIsLeftAlone()
    {
        var context = ForEachFixture.Context(new IrFunction { Addr = 0x1000 });
        var helper = ForEachFixture.Native(0x2000, new Const(0x6393730));
        Assert.Equal(helper, Il2CppLowering.ClassArgument(context, helper));
    }

    [Fact]
    public void PlainValueIsLeftAlone()
    {
        var context = ForEachFixture.Context(new IrFunction { Addr = 0x1000 });
        context.Env.Slots[0x6393730] = (Il2CppProgram.UsageKind.TypeInfo, 7);
        Assert.Equal(new Const(0x6393730), Il2CppLowering.ClassArgument(context, new Const(0x6393730)));
    }
}
