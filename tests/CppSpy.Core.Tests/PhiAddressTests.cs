using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class PhiAddressTests
{
    private static Var Defined(Expr value)
    {
        var variable = new Var(RegClass.Int, 23);
        variable.Def = new Assign(variable, value);
        return variable;
    }

    private static PhiNode PhiOf(params Expr[] inputs)
    {
        var phi = new PhiNode(new Var(RegClass.Int, 23), new Var(RegClass.Int, 23));
        foreach (var input in inputs) phi.Inputs[new Block((ulong)phi.Inputs.Count)] = input;
        return phi;
    }

    [Fact]
    public void APhiOfTheSameFieldAddressIsThatAddress()
    {
        var self = new Var(RegClass.Int, 0);
        var address = new Bin(BinOp.Add, new VarRef(self), new Const(8), 64);
        var phi = PhiOf(new VarRef(Defined(address)), new VarRef(Defined(address with { })));
        Assert.Equal(address, Il2CppLowering.SameAddressInputs(phi, 4));
    }

    [Fact]
    public void APhiOfDifferentAddressesStaysAPhi()
    {
        var self = new Var(RegClass.Int, 0);
        var phi = PhiOf(new VarRef(Defined(new Bin(BinOp.Add, new VarRef(self), new Const(8), 64))), new VarRef(Defined(new Bin(BinOp.Add, new VarRef(self), new Const(12), 64))));
        Assert.Null(Il2CppLowering.SameAddressInputs(phi, 4));
    }

    [Fact]
    public void ALoopPhiStaysAPhi()
    {
        var self = new Var(RegClass.Int, 0);
        var phi = PhiOf(new VarRef(Defined(new Bin(BinOp.Add, new VarRef(self), new Const(8), 64))));
        var next = Defined(new Bin(BinOp.Add, new VarRef(phi.Dst), new Const(4), 64));
        phi.Inputs[new Block(9)] = new VarRef(next);
        Assert.Null(Il2CppLowering.SameAddressInputs(phi, 4));
    }
}
