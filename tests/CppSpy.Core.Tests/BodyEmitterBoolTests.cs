using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterBoolTests
{
    private static readonly Cmp Left = new(Cc.Eq, new Const(1, 32), new Const(2, 32), 32);
    private static readonly Cmp Right = new(Cc.Lt, new Const(3, 32), new Const(4, 32), 32);

    private static Select AsInt(Expr condition) => new(condition, new Const(1, 32), new Const(0, 32));

    [Fact]
    public void OrOfSelectedFlagsBecomesOrOfConditions()
    {
        var result = BodyEmitter.BoolOperand(new Bin(BinOp.Or, AsInt(Left), AsInt(Right), 32), _ => false);
        Assert.Equal(new Bin(BinOp.Or, Left, Right, 32), result);
    }

    [Fact]
    public void InvertedSelectBecomesNot()
    {
        var result = BodyEmitter.BoolOperand(new Bin(BinOp.And, new Select(Left, new Const(0, 32), new Const(1, 32)), AsInt(Right), 32), _ => false);
        Assert.Equal(new Bin(BinOp.And, new BoolNot(Left), Right, 32), result);
    }

    [Fact]
    public void IntegerOperandKeepsTheExpressionAsItIs()
    {
        Assert.Null(BodyEmitter.BoolOperand(new Bin(BinOp.Or, AsInt(Left), new Const(5, 32), 32), _ => false));
        Assert.Null(BodyEmitter.BoolOperand(new Bin(BinOp.Or, new Select(new Const(7, 32), new Const(1, 32), new Const(0, 32)), AsInt(Right), 32), _ => false));
    }

    [Fact]
    public void ToggledAndMaskedFlagsBecomeBool()
    {
        var toggled = new Bin(BinOp.Xor, AsInt(Right), new Const(1, 32), 32);
        var result = BodyEmitter.BoolOperand(new Bin(BinOp.And, new Bin(BinOp.And, AsInt(Left), new Const(1, 32), 32), toggled, 32), _ => false);
        Assert.Equal(new Bin(BinOp.And, Left, new BoolNot(Right), 32), result);
    }
}
