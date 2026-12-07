using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class AtomicLiftTests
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

    private static List<Stmt> Statements(IrFunction function) => function.Blocks.SelectMany(block => block.Stmts).ToList();

    private static Var Reg(IrFunction function, int register) => function.Arch(RegClass.Int, register);

    [Theory]
    [InlineData(0x885F7C08u, "ldxr w8, [x0]")]
    [InlineData(0x88097C08u, "stxr w9, w8, [x0]")]
    [InlineData(0xC85FFC41u, "ldaxr x1, [x2]")]
    [InlineData(0x080AFC6Bu, "stlxrb w10, w11, [x3]")]
    public void ExclusiveWordsMatchTheDisassembler(uint word, string text)
    {
        var instructions = Arm64Disassembler.Disassemble(BitConverter.GetBytes(word), Base);
        Assert.Single(instructions);
        Assert.Equal(text, $"{instructions[0].Mnemonic} {instructions[0].OpStr}".Trim());
    }

    [Theory]
    [InlineData(0x885F7C08u)]
    [InlineData(0x88097C08u)]
    [InlineData(0xC85FFC41u)]
    [InlineData(0x080AFC6Bu)]
    [InlineData(0xB8210040u)]
    [InlineData(0xF8E380A4u)]
    [InlineData(0x38221083u)]
    [InlineData(0x782520E6u)]
    [InlineData(0xF829316Au)]
    [InlineData(0x88A07C41u)]
    [InlineData(0xC8A37CA4u)]
    [InlineData(0x08AC7DCDu)]
    public void AtomicWordsAreLifted(uint word)
    {
        var function = Lift(word, Ret);
        Assert.Equal(0, function.Unliftable);
        Assert.DoesNotContain(Statements(function), statement => statement is AsmStmt);
    }

    [Theory]
    [InlineData(0xC87F0440u)]
    [InlineData(0xB8216040u)]
    [InlineData(0xB8BFC000u)]
    public void PairAndMinMaxAtomicsStayUnlifted(uint word)
    {
        var function = Lift(word, Ret);
        Assert.Equal(1, function.Unliftable);
    }

    [Fact]
    public void StoreExclusiveWritesTheValueAndZeroStatus()
    {
        var function = Lift(0x88097C08u, Ret);
        var store = Assert.Single(Statements(function).OfType<StoreStmt>());
        Assert.Equal(4, store.Bytes);
        Assert.Equal(new VarRef(Reg(function, 0)), store.Address);
        Assert.Equal(new Trunc(new VarRef(Reg(function, 8)), 32), store.Value);
        Assert.Contains(Statements(function).OfType<Assign>(), assign => assign.Dst == Reg(function, 9) && assign.Value == new Ext(false, 32, new Const(0, 32)));
    }

    [Fact]
    public void LoadExclusiveReadsMemoryIntoTheRegister()
    {
        var function = Lift(0x885F7C08u, Ret);
        Assert.Contains(Statements(function).OfType<Assign>(), assign => assign.Dst == Reg(function, 8) && assign.Value == new Ext(false, 32, new Load(new VarRef(Reg(function, 0)), 4)));
    }

    [Fact]
    public void AddUpdateStoresTheSumAndReturnsTheOldValue()
    {
        var function = Lift(0xB8210040u, Ret);
        var statements = Statements(function);
        var loaded = Assert.Single(statements.OfType<Assign>(), assign => assign.Value == new Load(new VarRef(Reg(function, 2)), 4));
        var store = Assert.Single(statements.OfType<StoreStmt>());
        Assert.Equal(new Bin(BinOp.Add, new VarRef(loaded.Dst), new Trunc(new VarRef(Reg(function, 1)), 32), 32), store.Value);
        Assert.Contains(statements.OfType<Assign>(), assign => assign.Dst == Reg(function, 0) && assign.Value == new Ext(false, 32, new VarRef(loaded.Dst)));
    }

    [Fact]
    public void SwapStoresTheNewValueAndReturnsTheOldValue()
    {
        var function = Lift(0xF8E380A4u, Ret);
        var statements = Statements(function);
        var loaded = Assert.Single(statements.OfType<Assign>(), assign => assign.Value == new Load(new VarRef(Reg(function, 5)), 8));
        var store = Assert.Single(statements.OfType<StoreStmt>());
        Assert.Equal(8, store.Bytes);
        Assert.Equal(new VarRef(Reg(function, 3)), store.Value);
        Assert.Contains(statements.OfType<Assign>(), assign => assign.Dst == Reg(function, 4) && assign.Value == new VarRef(loaded.Dst));
    }

    [Fact]
    public void ClearBitsStoresTheOldValueWithTheOperandInverted()
    {
        var function = Lift(0x38221083u, Ret);
        var store = Assert.Single(Statements(function).OfType<StoreStmt>());
        Assert.Equal(1, store.Bytes);
        var bits = Assert.IsType<Bin>(store.Value);
        Assert.Equal(BinOp.And, bits.Op);
        Assert.Equal(8, bits.Width);
        Assert.Equal(UnOp.Not, Assert.IsType<Un>(bits.B).Op);
    }

    [Fact]
    public void CompareSwapStoresTheReplacementOnlyWhenTheExpectedValueMatches()
    {
        var function = Lift(0x88A07C41u, Ret);
        var statements = Statements(function);
        var loaded = Assert.Single(statements.OfType<Assign>(), assign => assign.Value == new Load(new VarRef(Reg(function, 2)), 4));
        var store = Assert.Single(statements.OfType<StoreStmt>());
        var select = Assert.IsType<Select>(store.Value);
        Assert.Equal(new VarRef(loaded.Dst), select.IfFalse);
        Assert.Equal(new Trunc(new VarRef(Reg(function, 1)), 32), select.IfTrue);
        var compare = Assert.IsType<Cmp>(select.Cond);
        Assert.Equal(Cc.Eq, compare.Cc);
        Assert.Equal(new VarRef(loaded.Dst), compare.A);
        Assert.Equal(new Trunc(new VarRef(Reg(function, 0)), 32), compare.B);
        Assert.Contains(statements.OfType<Assign>(), assign => assign.Dst == Reg(function, 0) && assign.Value == new Ext(false, 32, new VarRef(loaded.Dst)));
    }
}
