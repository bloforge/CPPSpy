using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class VectorSpillTests
{
    private static void Spill(IrFunction function, int bits, Load reload)
    {
        var block = Block(function, 0x1000);
        var value = new Var(RegClass.Float, 0, 1) { Bits = bits };
        var spill = new StoreStmt(new StackAddr(-0x20), new VarRef(value), 16, true);
        Add(block, spill);
        Add(block, new ExprStmt(Call(Consume, reload)));
        Add(block, new Return());
    }

    private static StoreStmt Stored(IrFunction function) => (StoreStmt)function.Blocks[0].Stmts[0];

    [Fact]
    public void NarrowsASpilledFloatThatIsReadBackAsAFloat()
    {
        var function = new IrFunction { Addr = 0x1000 };
        Spill(function, 32, new Load(new StackAddr(-0x20), 4, IsFloat: true));

        Il2CppLowering.NarrowVectorSpills(function);

        Assert.Equal(4, Stored(function).Bytes);
    }

    [Fact]
    public void LeavesAWholeVectorSpill()
    {
        var function = new IrFunction { Addr = 0x1000 };
        Spill(function, 128, new Load(new StackAddr(-0x20), 4, IsFloat: true));

        Il2CppLowering.NarrowVectorSpills(function);

        Assert.Equal(16, Stored(function).Bytes);
    }

    [Fact]
    public void LeavesASpillWhoseUpperLaneIsRead()
    {
        var function = new IrFunction { Addr = 0x1000 };
        Spill(function, 32, new Load(new StackAddr(-0x1C), 4, IsFloat: true));

        Il2CppLowering.NarrowVectorSpills(function);

        Assert.Equal(16, Stored(function).Bytes);
    }
}
