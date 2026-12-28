using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class SimdLiftTests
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
        return instructions[0].Mnemonic;
    }

    private static void AssertLifted(uint word)
    {
        var function = Lift(word, Ret);
        Assert.Equal(0, function.Unliftable);
        Assert.DoesNotContain(function.Blocks.SelectMany(block => block.Stmts), statement => statement is AsmStmt);
    }

    private static uint[] Evaluate(uint word, Dictionary<int, uint[]> registers)
    {
        var function = Lift(word, Ret);
        var assign = function.Blocks.SelectMany(block => block.Stmts).OfType<Assign>().Single(a => a.Dst.Class == RegClass.Float);
        var pack = Assert.IsType<Pack>(assign.Value);
        return pack.Lanes.Select(lane => EvaluateLane(lane, registers)).ToArray();
    }

    private static uint EvaluateLane(Expr lane, Dictionary<int, uint[]> registers) => lane switch
    {
        Lane { Vec: VarRef vec } l => registers[vec.Var.Reg][l.Index],
        FConst { Value: 0 } => 0,
        Cvt { Kind: CvtKind.BitsToFloat } cvt => EvaluateLane(cvt.A, registers),
        Select select => EvaluateCondition(select.Cond, registers) ? EvaluateLane(select.IfTrue, registers) : EvaluateLane(select.IfFalse, registers),
        Const constant => unchecked((uint)constant.Value),
        Cvt { Kind: CvtKind.FloatToBits } bits => EvaluateLane(bits.A, registers),
        Bin { Op: BinOp.Add } add => EvaluateLane(add.A, registers) + EvaluateLane(add.B, registers),
        Bin { Op: BinOp.Sub } sub => EvaluateLane(sub.A, registers) - EvaluateLane(sub.B, registers),
        Bin { Op: BinOp.Mul } mul => EvaluateLane(mul.A, registers) * EvaluateLane(mul.B, registers),
        Bin { Op: BinOp.And } and => EvaluateLane(and.A, registers) & EvaluateLane(and.B, registers),
        Bin { Op: BinOp.Or } or => EvaluateLane(or.A, registers) | EvaluateLane(or.B, registers),
        Bin { Op: BinOp.Xor } xor => EvaluateLane(xor.A, registers) ^ EvaluateLane(xor.B, registers),
        Un { Op: UnOp.Not } not => ~EvaluateLane(not.A, registers),
        Cvt { Kind: CvtKind.FloatToSInt } toSigned => unchecked((uint)(int)BitConverter.UInt32BitsToSingle(EvaluateLane(toSigned.A, registers))),
        Cvt { Kind: CvtKind.FloatToUInt } toUnsigned => (uint)BitConverter.UInt32BitsToSingle(EvaluateLane(toUnsigned.A, registers)),
        Cvt { Kind: CvtKind.SIntToFloat } fromSigned => BitConverter.SingleToUInt32Bits((int)EvaluateLane(fromSigned.A, registers)),
        Cvt { Kind: CvtKind.UIntToFloat } fromUnsigned => BitConverter.SingleToUInt32Bits(EvaluateLane(fromUnsigned.A, registers)),
        FUn { Op: FOp.Floor } floor => BitConverter.SingleToUInt32Bits(MathF.Floor(BitConverter.UInt32BitsToSingle(EvaluateLane(floor.A, registers)))),
        FUn { Op: FOp.Ceil } ceiling => BitConverter.SingleToUInt32Bits(MathF.Ceiling(BitConverter.UInt32BitsToSingle(EvaluateLane(ceiling.A, registers)))),
        FUn { Op: FOp.Trunc } truncate => BitConverter.SingleToUInt32Bits(MathF.Truncate(BitConverter.UInt32BitsToSingle(EvaluateLane(truncate.A, registers)))),
        FUn { Op: FOp.Abs } abs => EvaluateLane(abs.A, registers) & 0x7FFFFFFF,
        _ => throw new InvalidOperationException($"unexpected lane {lane.GetType().Name}"),
    };

    private static bool EvaluateCondition(Expr condition, Dictionary<int, uint[]> registers)
    {
        var cmp = Assert.IsType<Cmp>(condition);
        if (!cmp.IsFloat) return EvaluateIntegerCondition(cmp, registers);
        float a = BitConverter.UInt32BitsToSingle(EvaluateLane(cmp.A, registers)), b = BitConverter.UInt32BitsToSingle(EvaluateLane(cmp.B, registers));
        return cmp.Cc switch
        {
            Cc.Eq => a == b,
            Cc.Ge => a >= b,
            Cc.Gt => a > b,
            _ => throw new InvalidOperationException($"unexpected condition {cmp.Cc}"),
        };
    }

    private static bool EvaluateIntegerCondition(Cmp cmp, Dictionary<int, uint[]> registers)
    {
        uint a = EvaluateLane(cmp.A, registers), b = EvaluateLane(cmp.B, registers);
        return cmp.Cc switch
        {
            Cc.Eq => a == b,
            Cc.Gt => (int)a > (int)b,
            Cc.Ge => (int)a >= (int)b,
            Cc.Lt => (int)a < (int)b,
            Cc.Hi => a > b,
            Cc.Hs => a >= b,
            Cc.Lo => a < b,
            _ => throw new InvalidOperationException($"unexpected condition {cmp.Cc}"),
        };
    }

    private static readonly Dictionary<int, uint[]> Inputs = new()
    {
        [1] = new uint[] { 0x1, 0x2, 0x3, 0x4 },
        [2] = new uint[] { 0xA1, 0xA2, 0xA3, 0xA4 },
    };

    [Theory]
    [InlineData(0x4E823820u, "zip1", new uint[] { 0x1, 0xA1, 0x2, 0xA2 })]
    [InlineData(0x4E827820u, "zip2", new uint[] { 0x3, 0xA3, 0x4, 0xA4 })]
    [InlineData(0x4E821820u, "uzp1", new uint[] { 0x1, 0x3, 0xA1, 0xA3 })]
    [InlineData(0x4E825820u, "uzp2", new uint[] { 0x2, 0x4, 0xA2, 0xA4 })]
    [InlineData(0x4E822820u, "trn1", new uint[] { 0x1, 0xA1, 0x3, 0xA3 })]
    [InlineData(0x4E826820u, "trn2", new uint[] { 0x2, 0xA2, 0x4, 0xA4 })]
    [InlineData(0x0E823820u, "zip1", new uint[] { 0x1, 0xA1, 0, 0 })]
    [InlineData(0x0E827820u, "zip2", new uint[] { 0x2, 0xA2, 0, 0 })]
    [InlineData(0x0E821820u, "uzp1", new uint[] { 0x1, 0xA1, 0, 0 })]
    [InlineData(0x0E825820u, "uzp2", new uint[] { 0x2, 0xA2, 0, 0 })]
    [InlineData(0x0E822820u, "trn1", new uint[] { 0x1, 0xA1, 0, 0 })]
    [InlineData(0x0E826820u, "trn2", new uint[] { 0x2, 0xA2, 0, 0 })]
    public void PermuteLanesMatchTheArmManual(uint word, string mnemonic, uint[] expected)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        var result = Evaluate(word, Inputs);
        Assert.Equal(expected, result);
    }

    private static readonly Dictionary<int, uint[]> FloatInputs = new()
    {
        [1] = new uint[] { 0x3F800000, 0x40000000, 0xC0400000, 0x40800000 },
        [2] = new uint[] { 0x3F800000, 0x3F800000, 0xC0000000, 0x40A00000 },
    };

    [Theory]
    [InlineData(0x4E22E420u, "fcmeq", new uint[] { 0xFFFFFFFF, 0, 0, 0 })]
    [InlineData(0x6E22E420u, "fcmge", new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0, 0 })]
    [InlineData(0x6EA2E420u, "fcmgt", new uint[] { 0, 0xFFFFFFFF, 0, 0 })]
    [InlineData(0x6E22EC20u, "facge", new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0 })]
    [InlineData(0x6EA2EC20u, "facgt", new uint[] { 0, 0xFFFFFFFF, 0xFFFFFFFF, 0 })]
    public void FloatCompareLanesMatchTheArmManual(uint word, string mnemonic, uint[] expected)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        Assert.Equal(expected, Evaluate(word, FloatInputs));
    }

    [Theory]
    [InlineData(0x4EA1B820u, "fcvtzs", new uint[] { 0x1, 0xFFFFFFFE, 0x3, 0 }, 0x3FC00000u, 0xC0200000u, 0x40400000u, 0xBF000000u)]
    [InlineData(0x6EA1B820u, "fcvtzu", new uint[] { 0x1, 0x2, 0x3, 0 }, 0x3FC00000u, 0x40200000u, 0x40400000u, 0x3F000000u)]
    [InlineData(0x4E21D820u, "scvtf", new uint[] { 0x3F800000, 0xC0000000, 0x40400000, 0 }, 1u, 0xFFFFFFFEu, 3u, 0u)]
    [InlineData(0x6E21D820u, "ucvtf", new uint[] { 0x3F800000, 0x40000000, 0x40400000, 0 }, 1u, 2u, 3u, 0u)]
    [InlineData(0x4E219820u, "frintm", new uint[] { 0x3F800000, 0xC0400000, 0x40400000, 0xBF800000 }, 0x3FC00000u, 0xC0200000u, 0x40400000u, 0xBF000000u)]
    [InlineData(0x4EA19820u, "frintz", new uint[] { 0x3F800000, 0xC0000000, 0x40400000, 0x80000000 }, 0x3FC00000u, 0xC0200000u, 0x40400000u, 0xBF000000u)]
    [InlineData(0x4EA18820u, "frintp", new uint[] { 0x40000000, 0xC0000000, 0x40400000, 0x80000000 }, 0x3FC00000u, 0xC0200000u, 0x40400000u, 0xBF000000u)]
    public void VectorConvertLanesMatchTheArmManual(uint word, string mnemonic, uint[] expected, uint a0, uint a1, uint a2, uint a3)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        var inputs = new Dictionary<int, uint[]> { [1] = new[] { a0, a1, a2, a3 } };
        Assert.Equal(expected, Evaluate(word, inputs));
    }

    private static readonly Dictionary<int, uint[]> LogicInputs = new()
    {
        [0] = new uint[] { 0xF0F0F0F0, 0x0F0F0F0F, 0xFFFF0000, 0x00000000 },
        [1] = new uint[] { 0xFF00FF00, 0x12345678, 0xAAAAAAAA, 0x55555555 },
        [2] = new uint[] { 0x0FF00FF0, 0x0000FFFF, 0x55555555, 0x00000000 },
    };

    [Theory]
    [InlineData(0x4E221C20u, "and", new uint[] { 0x0F000F00, 0x00005678, 0, 0 })]
    [InlineData(0x4E621C20u, "bic", new uint[] { 0xF000F000, 0x12340000, 0xAAAAAAAA, 0x55555555 })]
    [InlineData(0x4EA21C20u, "orr", new uint[] { 0xFFF0FFF0, 0x1234FFFF, 0xFFFFFFFF, 0x55555555 })]
    [InlineData(0x4EE21C20u, "orn", new uint[] { 0xFF0FFF0F, 0xFFFF5678, 0xAAAAAAAA, 0xFFFFFFFF })]
    [InlineData(0x6E221C20u, "eor", new uint[] { 0xF0F0F0F0, 0x1234A987, 0xFFFFFFFF, 0x55555555 })]
    [InlineData(0x6E621C20u, "bsl", new uint[] { 0xFF00FF00, 0x0204F6F8, 0xAAAA5555, 0 })]
    [InlineData(0x6EA21C20u, "bit", new uint[] { 0xFF00FF00, 0x0F0F5678, 0xAAAA0000, 0 })]
    [InlineData(0x6EE21C20u, "bif", new uint[] { 0xF0F0F0F0, 0x12340F0F, 0xFFFFAAAA, 0x55555555 })]
    public void VectorLogicLanesMatchTheArmManual(uint word, string mnemonic, uint[] expected)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        Assert.Equal(expected, Evaluate(word, LogicInputs));
    }

    [Theory]
    [InlineData(0x4C407820u, "ld1", 4)]
    [InlineData(0x0C407820u, "ld1", 2)]
    public void LoadStructureReadsConsecutiveWords(uint word, string mnemonic, int lanes)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        var assign = Lift(word, Ret).Blocks.SelectMany(block => block.Stmts).OfType<Assign>().Single(a => a.Dst.Class == RegClass.Float);
        var pack = Assert.IsType<Pack>(assign.Value);
        Assert.Equal(4, pack.Lanes.Count);
        for (int i = 0; i < lanes; i++)
        {
            var load = Assert.IsType<Load>(pack.Lanes[i]);
            Assert.Equal(4, load.Bytes);
            Assert.True(load.IsFloat);
            AssertAddress(load.Addr, 4 * i);
        }
        for (int i = lanes; i < 4; i++) Assert.Equal(new FConst(0, false), pack.Lanes[i]);
    }

    [Theory]
    [InlineData(0x4C007820u, "st1", 4)]
    [InlineData(0x0C007820u, "st1", 2)]
    public void StoreStructureWritesConsecutiveWords(uint word, string mnemonic, int lanes)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        var stores = Lift(word, Ret).Blocks.SelectMany(block => block.Stmts).OfType<StoreStmt>().ToList();
        Assert.Equal(lanes, stores.Count);
        for (int i = 0; i < lanes; i++)
        {
            Assert.Equal(4, stores[i].Bytes);
            var lane = Assert.IsType<Lane>(stores[i].Value);
            Assert.Equal(i, lane.Index);
            AssertAddress(stores[i].Address, 4 * i);
        }
    }

    private static void AssertAddress(Expr address, int offset)
    {
        if (offset == 0)
        {
            AssertBaseRegister(address);
            return;
        }
        var add = Assert.IsType<Bin>(address);
        Assert.Equal(BinOp.Add, add.Op);
        AssertBaseRegister(add.A);
        Assert.Equal(offset, Assert.IsType<Const>(add.B).Value);
    }

    private static void AssertBaseRegister(Expr address)
    {
        var reference = Assert.IsType<VarRef>(address);
        Assert.Equal(RegClass.Int, reference.Var.Class);
        Assert.Equal(1, reference.Var.Reg);
    }

    [Theory]
    [InlineData(0x6E022020u, "ext", new uint[] { 0x2, 0x3, 0x4, 0xA1 })]
    [InlineData(0x6E026020u, "ext", new uint[] { 0x4, 0xA1, 0xA2, 0xA3 })]
    [InlineData(0x2E022020u, "ext", new uint[] { 0x2, 0xA1, 0, 0 })]
    public void ExtractLanesMatchTheArmManual(uint word, string mnemonic, uint[] expected)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        Assert.Equal(expected, Evaluate(word, Inputs));
    }

    [Theory]
    [InlineData(0x6E021020u)]
    [InlineData(0x2E024020u)]
    public void ExtractWithUnalignedOffsetStaysUnlifted(uint word)
    {
        Assert.Equal(1, Lift(word, Ret).Unliftable);
    }

    [Theory]
    [InlineData(0x0D409020u, 1, false)]
    [InlineData(0x4D408020u, 2, false)]
    [InlineData(0x4D409020u, 3, false)]
    [InlineData(0x0DDF9020u, 1, true)]
    public void LoadLaneKeepsTheOtherLanes(uint word, int index, bool post)
    {
        Assert.Equal("ld1", Mnemonic(word));
        AssertLifted(word);
        var statements = Lift(word, Ret).Blocks.SelectMany(block => block.Stmts).ToList();
        var assign = statements.OfType<Assign>().Single(a => a.Dst.Class == RegClass.Float);
        var pack = Assert.IsType<Pack>(assign.Value);
        for (int i = 0; i < 4; i++)
        {
            if (i == index)
            {
                var load = Assert.IsType<Load>(pack.Lanes[i]);
                Assert.Equal(4, load.Bytes);
                AssertAddress(load.Addr, 0);
            }
            else Assert.Equal(i, Assert.IsType<Lane>(pack.Lanes[i]).Index);
        }
        var moves = statements.OfType<Assign>().Where(a => a.Dst.Class == RegClass.Int).ToList();
        if (!post)
        {
            Assert.Empty(moves);
            return;
        }
        var add = Assert.IsType<Bin>(Assert.Single(moves).Value);
        Assert.Equal(4, Assert.IsType<Const>(add.B).Value);
    }

    [Fact]
    public void StoreLaneWritesOneWord()
    {
        Assert.Equal("st1", Mnemonic(0x4D008020u));
        AssertLifted(0x4D008020u);
        var store = Assert.Single(Lift(0x4D008020u, Ret).Blocks.SelectMany(block => block.Stmts).OfType<StoreStmt>());
        Assert.Equal(4, store.Bytes);
        Assert.Equal(2, Assert.IsType<Lane>(store.Value).Index);
        AssertAddress(store.Address, 0);
    }

    [Theory]
    [InlineData(0x4D40C820u, 4)]
    [InlineData(0x0D40C820u, 2)]
    public void LoadReplicateFillsTheLanes(uint word, int lanes)
    {
        Assert.Equal("ld1r", Mnemonic(word));
        AssertLifted(word);
        var assign = Lift(word, Ret).Blocks.SelectMany(block => block.Stmts).OfType<Assign>().Single(a => a.Dst.Class == RegClass.Float);
        var pack = Assert.IsType<Pack>(assign.Value);
        for (int i = 0; i < lanes; i++) AssertAddress(Assert.IsType<Load>(pack.Lanes[i]).Addr, 0);
        for (int i = lanes; i < 4; i++) Assert.Equal(new FConst(0, false), pack.Lanes[i]);
    }

    [Theory]
    [InlineData(0x0D405020u)]
    [InlineData(0x0DC19020u)]
    public void OtherLaneLoadsStayUnlifted(uint word)
    {
        Assert.Equal(1, Lift(word, Ret).Unliftable);
    }

    private static readonly Dictionary<int, uint[]> IntegerInputs = new()
    {
        [1] = new uint[] { 5, 0xFFFFFFFE, 7, 0x80000000 },
        [2] = new uint[] { 3, 1, 7, 1 },
    };

    [Theory]
    [InlineData(0x4EA28420u, "add", new uint[] { 8, 0xFFFFFFFF, 14, 0x80000001 })]
    [InlineData(0x6EA28420u, "sub", new uint[] { 2, 0xFFFFFFFD, 0, 0x7FFFFFFF })]
    [InlineData(0x4EA29C20u, "mul", new uint[] { 15, 0xFFFFFFFE, 49, 0x80000000 })]
    [InlineData(0x4EA26420u, "smax", new uint[] { 5, 1, 7, 1 })]
    [InlineData(0x6EA26420u, "umax", new uint[] { 5, 0xFFFFFFFE, 7, 0x80000000 })]
    [InlineData(0x4EA26C20u, "smin", new uint[] { 3, 0xFFFFFFFE, 7, 0x80000000 })]
    [InlineData(0x6EA26C20u, "umin", new uint[] { 3, 1, 7, 1 })]
    [InlineData(0x6EA28C20u, "cmeq", new uint[] { 0, 0, 0xFFFFFFFF, 0 })]
    [InlineData(0x4EA23420u, "cmgt", new uint[] { 0xFFFFFFFF, 0, 0, 0 })]
    [InlineData(0x4EA23C20u, "cmge", new uint[] { 0xFFFFFFFF, 0, 0xFFFFFFFF, 0 })]
    [InlineData(0x6EA23420u, "cmhi", new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0, 0xFFFFFFFF })]
    [InlineData(0x6EA23C20u, "cmhs", new uint[] { 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF })]
    [InlineData(0x0EA26420u, "smax", new uint[] { 5, 1, 0, 0 })]
    public void IntegerLanesMatchTheArmManual(uint word, string mnemonic, uint[] expected)
    {
        Assert.Equal(mnemonic, Mnemonic(word));
        AssertLifted(word);
        Assert.Equal(expected, Evaluate(word, IntegerInputs));
    }

    [Theory]
    [InlineData(0x4EE28420u)]
    [InlineData(0x4E628420u)]
    public void IntegerLanesOfOtherSizesStayUnlifted(uint word)
    {
        Assert.Equal(1, Lift(word, Ret).Unliftable);
    }
}
