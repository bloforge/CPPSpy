using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class CompoundAssignmentTests
{
    [Fact]
    public void FieldReadBackIntoItsOwnStoreIsCompound()
    {
        var self = new Var(RegClass.Int, 0);
        var target = new FieldAccess(new VarRef(self), 5, 4);
        var value = new Bin(BinOp.Add, new FieldAccess(new VarRef(self), 5, 4), new Const(1), 32);
        Assert.True(CompoundAssignment.TryMatch(target, value, out var op, out var operand));
        Assert.Equal("+=", op);
        Assert.Equal(new Const(1), operand);
    }

    [Fact]
    public void SignExtendedReadOfTheSameFieldIsCompound()
    {
        var self = new Var(RegClass.Int, 0);
        var target = new FieldAccess(new VarRef(self), 5, 4);
        var value = new Bin(BinOp.Add, new Ext(true, 32, new FieldAccess(new VarRef(self), 5, 4)), new Const(1), 32);
        Assert.True(CompoundAssignment.TryMatch(target, value, out var op, out _));
        Assert.Equal("+=", op);
    }

    [Fact]
    public void TruncatedResultOfTheSameFieldIsCompound()
    {
        var self = new Var(RegClass.Int, 0);
        var target = new FieldAccess(new VarRef(self), 5, 4);
        var value = new Trunc(new Bin(BinOp.Sub, new FieldAccess(new VarRef(self), 5, 4), new Const(1), 64), 32);
        Assert.True(CompoundAssignment.TryMatch(target, value, out var op, out _));
        Assert.Equal("-=", op);
    }

    [Fact]
    public void ReadOfAnotherFieldIsNotCompound()
    {
        var self = new Var(RegClass.Int, 0);
        var target = new FieldAccess(new VarRef(self), 5, 4);
        var value = new Bin(BinOp.Add, new FieldAccess(new VarRef(self), 6, 4), new Const(1), 32);
        Assert.False(CompoundAssignment.TryMatch(target, value, out _, out _));
    }

    [Fact]
    public void TargetWithACallInItsObjectIsNotCompound()
    {
        var target = new FieldAccess(new CallExpr(new ManagedTarget(1), new List<Expr>()), 5, 4);
        var value = new Bin(BinOp.Add, target, new Const(1), 32);
        Assert.False(CompoundAssignment.TryMatch(target, value, out _, out _));
    }

    [Fact]
    public void CallInTheOperandIsStillCompound()
    {
        var variable = new Var(RegClass.Int, 0);
        var call = new CallExpr(new ManagedTarget(1), new List<Expr>());
        var value = new Bin(BinOp.Add, new VarRef(variable), call, 32);
        Assert.True(CompoundAssignment.TryMatch(new VarRef(variable), value, out var op, out var operand));
        Assert.Equal("+=", op);
        Assert.Equal(call, operand);
    }

    [Theory]
    [InlineData(BinOp.Add, "+=")]
    [InlineData(BinOp.Sub, "-=")]
    [InlineData(BinOp.Mul, "*=")]
    [InlineData(BinOp.And, "&=")]
    [InlineData(BinOp.Or, "|=")]
    [InlineData(BinOp.Xor, "^=")]
    public void IntegerOperatorsMapToTheirCompoundForms(BinOp binOp, string expected)
    {
        var variable = new Var(RegClass.Int, 0);
        var value = new Bin(binOp, new VarRef(variable), new Const(3), 32);
        Assert.True(CompoundAssignment.TryMatch(new VarRef(variable), value, out var op, out _));
        Assert.Equal(expected, op);
    }

    [Theory]
    [InlineData(BinOp.Shl)]
    [InlineData(BinOp.SDiv)]
    [InlineData(BinOp.UDiv)]
    [InlineData(BinOp.LShr)]
    public void ShiftAndDivisionAreNotRewritten(BinOp binOp)
    {
        var variable = new Var(RegClass.Int, 0);
        var value = new Bin(binOp, new VarRef(variable), new Const(3), 32);
        Assert.False(CompoundAssignment.TryMatch(new VarRef(variable), value, out _, out _));
    }

    [Theory]
    [InlineData(FOp.Add, "+=")]
    [InlineData(FOp.Sub, "-=")]
    [InlineData(FOp.Mul, "*=")]
    [InlineData(FOp.Div, "/=")]
    public void FloatOperatorsMapToTheirCompoundForms(FOp fop, string expected)
    {
        var variable = new Var(RegClass.Float, 0);
        var value = new FBin(fop, new VarRef(variable), new FConst(1.5, false), false);
        Assert.True(CompoundAssignment.TryMatch(new VarRef(variable), value, out var op, out _));
        Assert.Equal(expected, op);
    }

    [Fact]
    public void CallTargetIsNeverPure()
    {
        var target = new CallExpr(new ManagedTarget(1), new List<Expr>());
        Assert.False(CompoundAssignment.IsPure(target));
    }
}
