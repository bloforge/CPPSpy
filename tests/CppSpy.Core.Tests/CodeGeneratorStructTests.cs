using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using static CppSpy.Core.Tests.ScriptEmitFixtures;

namespace CppSpy.Core.Tests;

public class CodeGeneratorStructTests
{
    private static readonly CsType Vector3 = new(CsTypeKind.Struct, "Vector3", 40, new TypeRef { Code = Et.ValueType, TypeDef = 40 }, null);
    private static readonly CsType Ints3 = new(CsTypeKind.Struct, "Int3", 41, new TypeRef { Code = Et.ValueType, TypeDef = 41 }, null);
    private static readonly CsType Big = new(CsTypeKind.Struct, "Big", 42, new TypeRef { Code = Et.ValueType, TypeDef = 42 }, null);

    private static string[] Lines(BoundMethod method) => Listing(Compile(method));

    [Fact]
    public void HomogeneousParameterArrivesInFloatRegisters()
    {
        var v = Var(1, "v", Vector3, VariableKind.Parameter, 0);
        var lines = Lines(Method("Take", CsTypes.Void, [v], []));
        Assert.Contains(lines, line => line.StartsWith("str s0,"));
        Assert.Contains(lines, line => line.StartsWith("str s1,"));
        Assert.Contains(lines, line => line.StartsWith("str s2,"));
        Assert.DoesNotContain(lines, line => line.StartsWith("str x1,"));
    }

    [Fact]
    public void HomogeneousReturnLoadsEachFloatIntoItsVectorRegister()
    {
        var v = Var(1, "v", Vector3, VariableKind.Parameter, 0);
        var lines = Lines(Method("Id", Vector3, [v], [], new BoundReturn(Read(v))));
        Assert.Contains(lines, line => line.StartsWith("ldr s0,"));
        Assert.Contains(lines, line => line.StartsWith("ldr s1,"));
        Assert.Contains(lines, line => line.StartsWith("ldr s2,"));
    }

    [Fact]
    public void CompositeStructArgumentUsesTwoIntegerRegisters()
    {
        var a = Var(1, "a", Ints3);
        var take = Symbol(9, "Take", CsTypes.Void, [Ints3]);
        var lines = Lines(Method("Caller", CsTypes.Void, [], [a],
            new BoundLocalDeclaration(a, null),
            new BoundExpressionStatement(new BoundCall(null, take, [Read(a)], CallKind.Static))));
        Assert.Contains(lines, line => line.StartsWith("ldr x0,"));
        Assert.Contains(lines, line => line.StartsWith("ldr w1,"));
    }

    [Fact]
    public void LargeStructArgumentIsPassedByPointerToACopy()
    {
        var b = Var(1, "b", Big);
        var take = Symbol(9, "Take", CsTypes.Void, [Big]);
        var compiled = Compile(Method("Caller", CsTypes.Void, [], [b],
            new BoundLocalDeclaration(b, null),
            new BoundExpressionStatement(new BoundCall(null, take, [Read(b)], CallKind.Static))));
        var lines = Listing(compiled);
        Assert.Contains(lines, line => line.StartsWith("add x10, sp,"));
        Assert.Contains(lines, line => line.StartsWith("add x0, sp,"));
    }

    [Fact]
    public void LargeStructReturnIsWrittenThroughTheIndirectResultRegister()
    {
        var b = Var(1, "b", Big, VariableKind.Parameter, 0);
        var callee = Lines(Method("Id", Big, [b], [], new BoundReturn(Read(b))));
        Assert.Contains(callee, line => line.StartsWith("str x8, [sp"));
        var take = Symbol(9, "Make", Big, []);
        var caller = Lines(Method("Caller", Big, [], [], new BoundReturn(new BoundCall(null, take, [], CallKind.Static))));
        Assert.Contains(caller, line => line.StartsWith("add x8, sp,"));
    }

    [Fact]
    public void StructArgumentsPastTheFloatRegistersGoToTheStack()
    {
        var a = Var(1, "a", Vector3, VariableKind.Parameter, 0);
        var b = Var(2, "b", Vector3, VariableKind.Parameter, 1);
        var c = Var(3, "c", Vector3, VariableKind.Parameter, 2);
        var lines = Lines(Method("Three", CsTypes.Void, [a, b, c], []));
        Assert.Contains(lines, line => line.StartsWith("add x9, x29,"));
    }

    [Fact]
    public void StructFieldReadsTheFloatAtItsUnboxedOffset()
    {
        var v = Var(1, "v", Vector3, VariableKind.Parameter, 0);
        var x = new FieldSymbol(0, 40, "x", CsTypes.Float, false, 16);
        var lines = Lines(Method("ReadX", CsTypes.Float, [v], [], new BoundReturn(new BoundFieldAccess(Read(v), x))));
        Assert.Contains(lines, line => line.StartsWith("ldr s0, [x9]") || line.StartsWith("ldr s0,"));
    }

    [Fact]
    public void StructLocalStartsZeroed()
    {
        var v = Var(1, "v", Vector3);
        var lines = Lines(Method("Zero", CsTypes.Void, [], [v], new BoundLocalDeclaration(v, null)));
        Assert.Contains(lines, line => line.StartsWith("str xzr,"));
    }

    [Fact]
    public void DefaultStructIsZeroedAndReturnedInFloatRegisters()
    {
        var lines = Lines(Method("Nothing", Vector3, [], [], new BoundReturn(new BoundDefault(Vector3))));
        Assert.Contains(lines, line => line.StartsWith("str xzr,"));
        Assert.Contains(lines, line => line.StartsWith("ldr s2,"));
    }
}
