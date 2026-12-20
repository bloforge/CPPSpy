using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class VtableObjectTests
{
    private static Assign ClassLoad(Block block, Var target, Var receiver)
    {
        var assign = new Assign(target, new Load(new VarRef(receiver), 8));
        target.Def = assign;
        Add(block, assign);
        return assign;
    }

    [Fact]
    public void DirectClassLoadGivesItsObject()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var receiver = Local("receiver");

        var result = Il2CppLowering.VtableObject(Context(function), new Load(new VarRef(receiver), 8));

        Assert.Equal(new VarRef(receiver), result);
    }

    [Fact]
    public void ClassPhiOfOneReceiverGivesThatReceiver()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var receiver = Local("receiver");
        var left = Block(function, 0x1010);
        var right = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var leftClass = Local("leftClass");
        var rightClass = Local("rightClass");
        ClassLoad(left, leftClass, receiver);
        ClassLoad(right, rightClass, receiver);
        var classPhi = new PhiNode(Local("class"), Local("classArch"));
        classPhi.Inputs[left] = new VarRef(leftClass);
        classPhi.Inputs[right] = new VarRef(rightClass);
        join.Phis.Add(classPhi);

        var result = Il2CppLowering.VtableObject(Context(function), new VarRef(classPhi.Dst));

        Assert.Equal(new VarRef(receiver), result);
    }

    [Fact]
    public void ClassPhiOfReceiversMergedByAPhiGivesThatPhi()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var leftReceiver = Local("leftReceiver");
        var rightReceiver = Local("rightReceiver");
        var left = Block(function, 0x1010);
        var right = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var leftClass = Local("leftClass");
        var rightClass = Local("rightClass");
        ClassLoad(left, leftClass, leftReceiver);
        ClassLoad(right, rightClass, rightReceiver);
        var receiverPhi = new PhiNode(Local("this"), Local("thisArch"));
        receiverPhi.Inputs[left] = new VarRef(leftReceiver);
        receiverPhi.Inputs[right] = new VarRef(rightReceiver);
        var classPhi = new PhiNode(Local("class"), Local("classArch"));
        classPhi.Inputs[left] = new VarRef(leftClass);
        classPhi.Inputs[right] = new VarRef(rightClass);
        join.Phis.Add(receiverPhi);
        join.Phis.Add(classPhi);

        var result = Il2CppLowering.VtableObject(Context(function), new VarRef(classPhi.Dst));

        Assert.Equal(new VarRef(receiverPhi.Dst), result);
    }

    [Fact]
    public void ClassPhiWithANonLoadInputIsNotAVtableObject()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var left = Block(function, 0x1010);
        var right = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var leftClass = Local("leftClass");
        var rightClass = Local("rightClass");
        leftClass.Def = new Assign(leftClass, new Const(0x7000));
        rightClass.Def = new Assign(rightClass, new Load(new VarRef(Local("receiver")), 8));
        var classPhi = new PhiNode(Local("class"), Local("classArch"));
        classPhi.Inputs[left] = new VarRef(leftClass);
        classPhi.Inputs[right] = new VarRef(rightClass);
        join.Phis.Add(classPhi);

        var result = Il2CppLowering.VtableObject(Context(function), new VarRef(classPhi.Dst));

        Assert.Null(result);
    }

    [Fact]
    public void ClassPhiWithoutAMatchingReceiverPhiIsNotAVtableObject()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var leftReceiver = Local("leftReceiver");
        var rightReceiver = Local("rightReceiver");
        var left = Block(function, 0x1010);
        var right = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var leftClass = Local("leftClass");
        var rightClass = Local("rightClass");
        ClassLoad(left, leftClass, leftReceiver);
        ClassLoad(right, rightClass, rightReceiver);
        var classPhi = new PhiNode(Local("class"), Local("classArch"));
        classPhi.Inputs[left] = new VarRef(leftClass);
        classPhi.Inputs[right] = new VarRef(rightClass);
        join.Phis.Add(classPhi);

        var result = Il2CppLowering.VtableObject(Context(function), new VarRef(classPhi.Dst));

        Assert.Null(result);
    }
}
