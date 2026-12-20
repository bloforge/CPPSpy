using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class NarrowIndexVarsTests
{
    private readonly Var _array = Local("array"), _index = Local("index");

    private LoweringContext Frame(out Block block)
    {
        var function = new IrFunction { Addr = 0x1000 };
        block = Block(function, 0x1000);
        var context = Context(function);
        context.Types[_array] = new CsType(CsKind.Ref, "GameObject", 64, false);
        context.Types[_index] = CsType.Int64;
        return context;
    }

    private void Start(Block block)
    {
        var init = new Assign(_index, new Const(0));
        _index.Def = init;
        Add(block, init);
    }

    private void Step(Block block) => Add(block, new Assign(_index, new Bin(BinOp.Add, new VarRef(_index), new Const(1))));

    private void Index(Block block) => Add(block, new ExprStmt(Call(Consume, new ArrayElem(new VarRef(_array), new VarRef(_index), 8))));

    [Fact]
    public void NarrowsACounterThatOnlyIndexesAnArray()
    {
        var context = Frame(out var block);
        Start(block);
        Index(block);
        Step(block);

        Assert.True(Il2CppLowering.NarrowIndexVars(context));
        Assert.Equal(CsType.Int32, context.Types[_index]);
    }

    [Fact]
    public void NarrowsACounterComparedWithTheLengthOfItsArray()
    {
        var context = Frame(out var block);
        Start(block);
        Add(block, new ExprStmt(new Cmp(Cc.Lt, new VarRef(_index), new ArrayLength(new VarRef(_array)))));
        Step(block);

        Assert.True(Il2CppLowering.NarrowIndexVars(context));
        Assert.Equal(CsType.Int32, context.Types[_index]);
    }

    [Fact]
    public void NarrowsACounterThatIsTruncatedToAnInt()
    {
        var context = Frame(out var block);
        Start(block);
        Index(block);
        Add(block, new ExprStmt(Call(Consume, new Trunc(new VarRef(_index), 32))));

        Assert.True(Il2CppLowering.NarrowIndexVars(context));
        Assert.Equal(CsType.Int32, context.Types[_index]);
    }

    [Fact]
    public void LeavesACounterThatIsPassedToACall()
    {
        var context = Frame(out var block);
        Start(block);
        Index(block);
        Add(block, new ExprStmt(Call(Consume, new VarRef(_index))));

        Il2CppLowering.NarrowIndexVars(context);

        Assert.Equal(CsType.Int64, context.Types[_index]);
    }

    [Fact]
    public void LeavesACounterWithAValueFromMemory()
    {
        var context = Frame(out var block);
        Start(block);
        Index(block);
        Add(block, new Assign(_index, new Load(new VarRef(_array), 8, true)));

        Il2CppLowering.NarrowIndexVars(context);

        Assert.Equal(CsType.Int64, context.Types[_index]);
    }

    [Fact]
    public void LeavesACounterThatNeverIndexesOrIsCompared()
    {
        var context = Frame(out var block);
        Start(block);
        Step(block);

        Assert.False(Il2CppLowering.NarrowIndexVars(context));
        Assert.Equal(CsType.Int64, context.Types[_index]);
    }

    [Fact]
    public void LeavesACounterStoredInAnotherLongVariable()
    {
        var context = Frame(out var block);
        var copy = Local("copy");
        context.Types[copy] = CsType.Int64;
        Start(block);
        Index(block);
        Add(block, new Assign(copy, new VarRef(_index)));
        copy.Def = block.Stmts[^1];
        Add(block, new ExprStmt(Call(Consume, new VarRef(copy))));

        Il2CppLowering.NarrowIndexVars(context);

        Assert.Equal(CsType.Int64, context.Types[_index]);
        Assert.Equal(CsType.Int64, context.Types[copy]);
    }
}
