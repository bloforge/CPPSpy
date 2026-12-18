using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class HookAsmTests
{
    private static uint Word(string text) => BitConverter.ToUInt32(Arm64Body.Assemble(text, 0).Value!, 0);

    private static byte[] Bytes(IEnumerable<string> lines) => Arm64Body.Assemble(string.Join("\n", lines), 0x2000).Value!;

    [Fact]
    public void MovzOfTwoIntoW9IsExactWord() => Assert.Equal(0x52800049u, Word("movz w9, #2"));

    [Fact]
    public void IntegerScaleMultipliesWithMul()
    {
        var text = HookAsm.ScaleText(Et.I4, "2").Value!.Replace("{original}", "0x1000", StringComparison.Ordinal);
        var expected = "stp x29, x30, [sp, #-16]!\nbl 0x1000\nmovz w9, #2\nmul w0, w0, w9\nldp x29, x30, [sp], #16\nret";
        Assert.Equal(Arm64Body.Assemble(expected, 0x2000).Value, Arm64Body.Assemble(text, 0x2000).Value);
    }

    [Fact]
    public void OneOverWholeNumberDividesWithSdiv()
    {
        var text = HookAsm.ScaleText(Et.I4, "0.5").Value!;
        Assert.Contains("sdiv w0, w0, w9", text);
        Assert.Contains("movz w9, #2", text);
    }

    [Fact]
    public void UnsignedDividesWithUdiv() => Assert.Contains("udiv x0, x0, x9", HookAsm.ScaleText(Et.U8, "0.25").Value!.Split('\n'));

    [Fact]
    public void FractionalIntegerScaleIsRefused()
    {
        var result = HookAsm.ScaleText(Et.I4, "1.5");
        Assert.False(result.IsOk);
        Assert.Contains("whole number", result.Error);
    }

    [Fact]
    public void FactorTooLargeForIntIsRefused() => Assert.False(HookAsm.ScaleText(Et.I4, "5000000000").IsOk);

    [Fact]
    public void LongScaleUsesXRegisters() => Assert.Contains("mul x0, x0, x9", HookAsm.ScaleText(Et.I8, "3").Value!.Split('\n'));

    [Fact]
    public void FloatScaleMultipliesWithFmul()
    {
        var lines = HookAsm.ScaleText(Et.R4, "2.5").Value!.Split('\n');
        Assert.Contains("fmov s1, w9", lines);
        Assert.Contains("fmul s0, s0, s1", lines);
    }

    [Fact]
    public void FloatScaleLoadsTheFactorBits()
    {
        uint bits = BitConverter.SingleToUInt32Bits(2.5f);
        var expected = new[] { $"movz w9, #{bits & 0xFFFF}", $"movk w9, #{bits >> 16}, lsl #16", "fmov s1, w9", "fmul s0, s0, s1" };
        var lines = HookAsm.ScaleText(Et.R4, "2.5").Value!.Split('\n');
        var body = lines.Skip(2).Take(4).ToArray();
        Assert.Equal(Bytes(expected), Bytes(body));
    }

    [Fact]
    public void DoubleScaleUsesDRegisters() => Assert.Contains("fmul d0, d0, d1", HookAsm.ScaleText(Et.R8, "1.5").Value!.Split('\n'));

    [Fact]
    public void BoolReturnCannotBeScaled() => Assert.False(HookAsm.ScaleText(Et.Boolean, "2").IsOk);

    [Fact]
    public void ScaleKeepsTheLinkRegisterAroundTheCall()
    {
        var lines = HookAsm.ScaleText(Et.I4, "2").Value!.Split('\n');
        Assert.Equal("stp x29, x30, [sp, #-16]!", lines[0]);
        Assert.Equal("ldp x29, x30, [sp], #16", lines[^2]);
        Assert.Equal("ret", lines[^1]);
    }

    [Fact]
    public void StaticLayoutStartsAtX0()
    {
        var slots = HookAsm.Layout(new byte[] { Et.I4, Et.R8, Et.Boolean }, isStatic: true).Value!;
        Assert.Equal(new HookAsm.ArgumentSlot(0, false, false), slots[0]);
        Assert.Equal(new HookAsm.ArgumentSlot(0, true, true), slots[1]);
        Assert.Equal(new HookAsm.ArgumentSlot(1, false, false), slots[2]);
    }

    [Fact]
    public void InstanceLayoutSkipsThisInX0()
    {
        var slots = HookAsm.Layout(new byte[] { Et.I8, Et.R4 }, isStatic: false).Value!;
        Assert.Equal(new HookAsm.ArgumentSlot(1, false, true), slots[0]);
        Assert.Equal(new HookAsm.ArgumentSlot(0, true, false), slots[1]);
    }

    [Fact]
    public void ReferenceParametersAreWideIntegers() => Assert.True(HookAsm.Layout(new byte[] { Et.Class }, isStatic: true).Value![0].Wide);

    [Fact]
    public void StructParameterIsRefused() => Assert.False(HookAsm.Layout(new byte[] { Et.I4, Et.ValueType }, isStatic: true).IsOk);

    [Fact]
    public void NinthIntegerParameterIsRefused() => Assert.False(HookAsm.Layout(Enumerable.Repeat(Et.I4, 9).ToArray(), isStatic: true).IsOk);

    [Fact]
    public void EighthIntegerParameterOfAnInstanceMethodIsRefused() => Assert.False(HookAsm.Layout(Enumerable.Repeat(Et.I4, 8).ToArray(), isStatic: false).IsOk);

    [Fact]
    public void BoolArgumentLoadsItsRegister()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(1, false, false), Et.Boolean, "true", null, "bool").Value!;
        Assert.Equal(new[] { "movz w1, #1" }, lines);
    }

    [Fact]
    public void NegativeWideArgumentFillsAllFourChunks()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(2, false, true), Et.I8, "-1", null, "long").Value!;
        Assert.Equal(new[] { "movz x2, #65535", "movk x2, #65535, lsl #16", "movk x2, #65535, lsl #32", "movk x2, #65535, lsl #48" }, lines);
        Assert.Equal(0xD29FFFE2u, Word("movz x2, #65535"));
    }

    [Fact]
    public void NarrowNegativeArgumentUsesTwoChunks()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(0, false, false), Et.I4, "-2", null, "int").Value!;
        Assert.Equal(new[] { "movz w0, #65534", "movk w0, #65535, lsl #16" }, lines);
    }

    [Fact]
    public void DoubleArgumentMovesThroughX9IntoDRegister()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(0, true, true), Et.R8, "0.5", null, "double").Value!;
        Assert.Equal("fmov d0, x9", lines[^1]);
        Assert.All(lines[..^1], line => Assert.Contains("x9", line));
    }

    [Fact]
    public void FloatArgumentUsesSRegister()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(3, true, false), Et.R4, "2", null, "float").Value!;
        Assert.Equal("fmov s3, w9", lines[^1]);
    }

    [Fact]
    public void NullPointerClearsTheRegister()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(3, false, true), Et.Class, "null", null, "Foo").Value!;
        Assert.Equal(new[] { "movz x3, #0" }, lines);
    }

    [Fact]
    public void NumberOutOfRangeForSmallIntegerIsRefused() => Assert.False(HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(0, false, false), Et.I1, "300", null, "sbyte").IsOk);

    [Fact]
    public void EnumMemberUsesItsValue()
    {
        var lines = HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(1, false, false), Et.I4, "Anything", 7, "Mode").Value!;
        Assert.Equal(new[] { "movz w1, #7" }, lines);
    }

    [Fact]
    public void FloatParameterRefusesIntegerRegister() => Assert.False(HookAsm.ArgumentLines(new HookAsm.ArgumentSlot(0, false, false), Et.R4, "1", null, "float").IsOk);

    [Fact]
    public void SplitArgumentReadsIndexAndValue() => Assert.Equal((2, "1.5"), HookAsm.SplitArgument("2=1.5").Value);

    [Fact]
    public void SplitArgumentKeepsEqualsInsideTheValue() => Assert.Equal("a=b", HookAsm.SplitArgument("0=a=b").Value!.Value);

    [Fact]
    public void SplitArgumentRefusesMissingIndex() => Assert.False(HookAsm.SplitArgument("x=1").IsOk);

    [Fact]
    public void ArgumentInputRoundTrips() => Assert.Equal((4, "true"), HookAsm.SplitArgument(HookAsm.ArgumentInput(4, "true")).Value);
}
