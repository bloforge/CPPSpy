using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ScalarLiftTests
{
    private const ulong Base = 0x100000;
    private const uint Ret = 0xD65F03C0;

    private static BinaryImage Image(uint[] words)
    {
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
        };
    }

    private static IrFunction Lift(params uint[] words)
    {
        var result = new Lifter(Image(words)).Lift(Base, (ulong)words.Length * 4);
        Assert.True(result.IsOk, result.Error);
        return result.Value!;
    }

    private static string Mnemonic(uint word)
    {
        var instructions = Arm64Disassembler.Disassemble(BitConverter.GetBytes(word), Base);
        Assert.Single(instructions);
        return $"{instructions[0].Mnemonic} {instructions[0].OpStr}".Trim();
    }

    private static Assign LiftedAssign(uint word, RegClass destination)
    {
        var function = Lift(word, Ret);
        Assert.Equal(0, function.Unliftable);
        return function.Blocks.SelectMany(block => block.Stmts).OfType<Assign>().Single(a => a.Dst.Class == destination);
    }

    [Theory]
    [InlineData(0x5E21D820u, "scvtf s0, s1", CvtKind.SIntToFloat, 32)]
    [InlineData(0x5E61D820u, "scvtf d0, d1", CvtKind.SIntToFloat, 64)]
    [InlineData(0x7E21D820u, "ucvtf s0, s1", CvtKind.UIntToFloat, 32)]
    [InlineData(0x7E61D820u, "ucvtf d0, d1", CvtKind.UIntToFloat, 64)]
    public void ScalarIntegerToFloatInVectorRegisterConvertsTheBits(uint word, string text, CvtKind kind, int bits)
    {
        Assert.Equal(text, Mnemonic(word));
        var assign = LiftedAssign(word, RegClass.Float);
        Assert.Equal(0, assign.Dst.Reg);
        var conversion = Assert.IsType<Cvt>(assign.Value);
        Assert.Equal(kind, conversion.Kind);
        Assert.Equal(bits, conversion.ToBits);
        Assert.Equal(bits, conversion.FromBits);
        var raw = Assert.IsType<Cvt>(conversion.A);
        Assert.Equal(CvtKind.FloatToBits, raw.Kind);
        Assert.Equal(bits, raw.FromBits);
    }

    [Theory]
    [InlineData(0x4EA00820u, "rev64 v0.4s, v1.4s", new[] { 1, 0, 3, 2 })]
    [InlineData(0x0EA00820u, "rev64 v0.2s, v1.2s", new[] { 1, 0, -1, -1 })]
    public void Rev64SwapsWordLanesInEachDoubleword(uint word, string text, int[] sources)
    {
        Assert.Equal(text, Mnemonic(word));
        var pack = Assert.IsType<Pack>(LiftedAssign(word, RegClass.Float).Value);
        for (int i = 0; i < 4; i++)
        {
            if (sources[i] < 0) { Assert.Equal(new FConst(0, false), pack.Lanes[i]); continue; }
            var lane = Assert.IsType<Lane>(pack.Lanes[i]);
            Assert.Equal(sources[i], lane.Index);
            Assert.Equal(1, Assert.IsType<VarRef>(lane.Vec).Var.Reg);
        }
    }

    [Fact]
    public void ScalarDoubleMultiplyByLowElementUsesTheLowDouble()
    {
        Assert.Equal("fmul d0, d1, v2.d[0]", Mnemonic(0x5FC29020u));
        var product = Assert.IsType<FBin>(LiftedAssign(0x5FC29020u, RegClass.Float).Value);
        Assert.Equal(FOp.Mul, product.Op);
        Assert.True(product.IsDouble);
        var left = Assert.IsType<Trunc>(product.A);
        Assert.Equal(64, left.Width);
        Assert.Equal(1, Assert.IsType<VarRef>(left.A).Var.Reg);
        var right = Assert.IsType<Trunc>(product.B);
        Assert.Equal(64, right.Width);
        Assert.Equal(2, Assert.IsType<VarRef>(right.A).Var.Reg);
    }

    [Fact]
    public void ScalarDoubleMultiplyByHighElementStaysUnlifted()
    {
        Assert.Equal("fmul d0, d1, v2.d[1]", Mnemonic(0x5FC29820u));
        Assert.Equal(1, Lift(0x5FC29820u, Ret).Unliftable);
    }

    [Fact]
    public void FixedPointFloatToIntegerScalesBeforeConverting()
    {
        Assert.Equal("fcvtzs w0, s1, #8", Mnemonic(0x1E18E020u));
        var conversion = Assert.IsType<Cvt>(Assert.IsType<Ext>(LiftedAssign(0x1E18E020u, RegClass.Int).Value).A);
        Assert.Equal(CvtKind.FloatToSInt, conversion.Kind);
        Assert.Equal(32, conversion.ToBits);
        var scaled = Assert.IsType<FBin>(conversion.A);
        Assert.Equal(FOp.Mul, scaled.Op);
        Assert.Equal(new FConst(256, false), scaled.B);
    }

    [Fact]
    public void FixedPointIntegerToFloatScalesAfterConverting()
    {
        Assert.Equal("ucvtf s0, w1, #8", Mnemonic(0x1E03E020u));
        var scaled = Assert.IsType<FBin>(LiftedAssign(0x1E03E020u, RegClass.Float).Value);
        Assert.Equal(FOp.Div, scaled.Op);
        Assert.Equal(new FConst(256, false), scaled.B);
        Assert.Equal(CvtKind.UIntToFloat, Assert.IsType<Cvt>(scaled.A).Kind);
    }

    [Fact]
    public void ExtractWithZeroShiftIsTheLowRegister()
    {
        Assert.Equal("extr x0, x1, x2, #0", Mnemonic(0x93C20020u));
        var value = Assert.IsType<VarRef>(LiftedAssign(0x93C20020u, RegClass.Int).Value);
        Assert.Equal(2, value.Var.Reg);
    }

    [Fact]
    public void ExtractJoinsBothRegisters()
    {
        var joined = Assert.IsType<Bin>(LiftedAssign(0x93C22020u, RegClass.Int).Value);
        Assert.Equal(BinOp.Or, joined.Op);
        var high = Assert.IsType<Bin>(joined.A);
        Assert.Equal(BinOp.Shl, high.Op);
        Assert.Equal(56, Assert.IsType<Const>(high.B).Value);
        var low = Assert.IsType<Bin>(joined.B);
        Assert.Equal(BinOp.LShr, low.Op);
        Assert.Equal(8, Assert.IsType<Const>(low.B).Value);
    }

    [Fact]
    public void PointerAuthenticationIsNotReadAsBitReverse()
    {
        Assert.Equal(UnOp.Rbit, Assert.IsType<Un>(LiftedAssign(0xDAC00020u, RegClass.Int).Value).Op);
        Assert.Equal(1, Lift(0xDAC10020u, Ret).Unliftable);
    }
}
