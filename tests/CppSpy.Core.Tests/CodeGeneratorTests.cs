using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Runtime;
using static CppSpy.Core.Tests.ScriptEmitFixtures;

namespace CppSpy.Core.Tests;

public class CodeGeneratorTests
{
    private static readonly CsType ObjectType = new(CsTypeKind.Object, "object", -1, new TypeRef { Code = Et.Object }, null);
    private static readonly CsType StringType = new(CsTypeKind.String, "string", -1, new TypeRef { Code = Et.String }, null);

    private static string Joined(CompiledMethod compiled) => string.Join("\n", Listing(compiled));

    private static void AssertBranchTargetsInside(CompiledMethod compiled)
    {
        var words = compiled.Words;
        var fixedWords = compiled.Fixups.Select(fixup => fixup.WordIndex).ToHashSet();
        for (int i = 0; i < words.Length; i++)
        {
            if (fixedWords.Contains(i)) continue;
            if (A64.BranchTarget((ulong)i * 4, words[i]) is not { } target) continue;
            if (A64.IsBl(words[i])) continue;
            Assert.True(target < (ulong)words.Length * 4 && target % 4 == 0, $"branch at word {i} leaves the code");
        }
    }

    [Fact]
    public void FrameRecordWrapsTheBody()
    {
        var method = Method("Nothing", CsTypes.Void, [], []);
        var compiled = Compile(method);
        var lines = Listing(compiled);
        Assert.Equal("sub sp, sp, #0x10", lines[0]);
        Assert.Equal("str x29, [sp]", lines[1]);
        Assert.Equal("str x30, [sp, #8]", lines[2]);
        Assert.Equal("mov x29, sp", lines[3]);
        Assert.Equal("ret", lines[^1]);
        Assert.Equal("add sp, sp, #0x10", lines[^2]);
        Assert.Equal("ldr x30, [sp, #8]", lines[^3]);
        Assert.Equal("ldr x29, [sp]", lines[^4]);
        Assert.Equal(16, compiled.FrameSize);
        Assert.Empty(compiled.Fixups);
    }

    [Fact]
    public void ParameterArithmeticUsesArgumentRegisters()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("Add1", CsTypes.Int, [a], [], new BoundReturn(new BoundBinary(BinaryOp.Add, Read(a), Int(1), CsTypes.Int)));
        var compiled = Compile(method);
        var text = Joined(compiled);
        Assert.Contains("str x0, [sp]", text);
        Assert.Contains("movz w0, #0x1", text);
        Assert.Contains("add w0, w1, w0", text);
        Assert.Equal(32, compiled.FrameSize);
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void NarrowIntegerArgumentsAreNormalizedOnEntry()
    {
        var sb = Var(1, "b", new CsType(CsTypeKind.SByte, "sbyte", -1, null, null), VariableKind.Parameter, 0);
        var method = Method("Narrow", CsTypes.Int, [sb], [], new BoundReturn(Read(sb)));
        var text = Joined(Compile(method));
        Assert.Contains("sxtb w0, w0", text);
    }

    [Fact]
    public void WhileLoopBranchesLandOnTheirLabels()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var i = Var(2, "i", CsTypes.Int, VariableKind.Local, 1);
        var method = Method("Loop", CsTypes.Int, [a], [i],
            new BoundLocalDeclaration(i, Int(0)),
            new BoundWhile(1, new BoundBinary(BinaryOp.Less, Read(i), Read(a), CsTypes.Bool),
                new BoundBlock([new BoundExpressionStatement(new BoundIncrement(new BoundVariableAccess(i), true, false))])),
            new BoundReturn(Read(i)));
        var compiled = Compile(method);
        var lines = Listing(compiled);
        Assert.Contains("cmp w1, w0", lines);
        Assert.Contains("cset w0, lt", lines);
        var words = compiled.Words;
        int exit = Array.FindIndex(words, word => A64.IsCbzCbnz(word) && (word & 0x1F) == 0);
        Assert.True(exit >= 0);
        ulong target = A64.BranchTarget((ulong)exit * 4, words[exit]) ?? throw new InvalidOperationException();
        Assert.Equal(Arm64Assembler.Assemble("ldr x0, [sp, #8]", 0).Value!, BitConverter.GetBytes(words[(int)(target / 4)]));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void StackArgumentsGoToTheOutgoingArea()
    {
        var parameters = Enumerable.Range(0, 9).Select(i => Var(10 + i, "p" + i, CsTypes.Int, VariableKind.Parameter, i)).ToList();
        var target = Symbol(9, "Target", CsTypes.Int, Enumerable.Repeat(CsTypes.Int, 9).ToList());
        var method = Method("Nine", CsTypes.Int, parameters, [],
            new BoundReturn(new BoundCall(null, target, parameters.Select(p => (BoundExpression)Read(p)).ToList(), CallKind.Static)));
        var compiled = Compile(method);
        var text = Joined(compiled);
        Assert.Contains("str x0, [sp, #0x10]", text);
        Assert.Contains("ldr x9, [x29, #0x10]", text);
        Assert.Contains("str x9, [sp]", text);
        Assert.Contains("str x11, [sp, #8]", text);
        Assert.Equal(0, compiled.FrameSize % 16);
        Assert.True(compiled.FrameSize >= 16 + 9 * 8 + 16);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)0x100900);
    }

    [Fact]
    public void DirectCallPassesTheMethodInfoFromItsSlot()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var target = Symbol(4, "Helper", CsTypes.Int, [CsTypes.Int]);
        var method = Method("Caller", CsTypes.Int, [a], [], new BoundReturn(new BoundCall(null, target, [Read(a)], CallKind.Static)));
        var compiled = Compile(method);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.PageAddress && fixup.Value == 0x200020);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.LoadPageOffset && fixup.Value == 0x200020);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100400);
        Assert.Contains("mov x1, x11", Listing(compiled));
    }

    [Fact]
    public void VirtualCallDispatchesThroughTheVtableEntry()
    {
        var self = Instance("Virt", CsTypes.Int, [], [],
            new BoundReturn(new BoundCall(new BoundThis(ClassType("Foo", 5)), Symbol(11, "Get", CsTypes.Int, [], isStatic: false, isVirtual: true), [], CallKind.Virtual)));
        var compiled = Compile(self);
        var lines = Listing(compiled);
        int load = lines.IndexOf("ldr x9, [x0]");
        Assert.True(load >= 0);
        Assert.Equal("ldr x10, [x9, #0x2b0]", lines[load + 1]);
        Assert.Equal("ldr x11, [x9, #0x2b8]", lines[load + 2]);
        Assert.Equal("blr x10", lines[load + 4]);
        Assert.Contains(lines, line => line == "cbz x0, " + line.Split(", ").Last() || line.StartsWith("cbz x0,"));
        Assert.DoesNotContain(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100B00);
    }

    [Fact]
    public void InterfaceCallResolvesTheImplementationThroughTheRuntime()
    {
        var self = Instance("Iface", CsTypes.Int, [], [],
            new BoundReturn(new BoundCall(new BoundThis(ClassType("Foo", 5)), Symbol(12, "Run", CsTypes.Int, [], isStatic: false, isVirtual: true), [], CallKind.Interface)));
        var compiled = Compile(self);
        var lines = Listing(compiled);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.ObjectGetVirtualMethod));
        int load = lines.IndexOf("ldr x10, [x11]");
        Assert.True(load >= 0);
        Assert.Equal("blr x10", lines[load + 2]);
        Assert.DoesNotContain("ldr x9, [x0]", lines);
    }

    [Fact]
    public void InstanceFieldUsesRuntimeOffsetAndNullCheck()
    {
        var field = new FieldSymbol(2, 5, "hp", CsTypes.Int, false, 0);
        var self = Instance("FieldRead", CsTypes.Int, [], [],
            new BoundReturn(new BoundFieldAccess(new BoundThis(ClassType("Foo", 5)), field)));
        var lines = Listing(Compile(self));
        Assert.Contains("ldr w0, [x9, #0x20]", lines);
        Assert.Contains(lines, line => line.StartsWith("cbz x9,"));
    }

    [Fact]
    public void StaticFieldInitializesTheClassBeforeAccess()
    {
        var stat = new FieldSymbol(3, 5, "count", CsTypes.Int, true, 0);
        var method = Method("StaticRead", CsTypes.Int, [], [], new BoundReturn(new BoundFieldAccess(null, stat)));
        var compiled = Compile(method);
        var lines = Listing(compiled);
        Assert.Contains("ldr x0, [x0, #0xb8]", lines);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.RuntimeClassInit));
        Assert.Contains("ldr w0, [x9, #0x28]", lines);
    }

    [Fact]
    public void ArrayElementIsBoundsCheckedAndScaled()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var arr = Var(2, "arr", ArrayOf(CsTypes.Int), VariableKind.Parameter, 1);
        var method = Method("Get", CsTypes.Int, [a, arr], [], new BoundReturn(new BoundArrayElement(Read(arr), Read(a))));
        var compiled = Compile(method);
        var lines = Listing(compiled);
        Assert.Contains("ldr x11, [x9, #0x18]", lines);
        Assert.Contains("cmp x10, x11", lines);
        Assert.Contains("lsl x10, x10, #2", lines);
        Assert.Contains("add x9, x9, #0x20", lines);
        Assert.Contains("ldr w0, [x9]", lines);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.RaiseException));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.GetCorlib));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void ArrayCreationCallsTheArrayHelperWithLength()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("Make", ArrayOf(CsTypes.Int), [a], [],
            new BoundReturn(new BoundArrayCreation(ArrayOf(CsTypes.Int), Read(a), [])));
        var compiled = Compile(method);
        var lines = Listing(compiled);
        Assert.Contains("ldr x1, [sp, #8]", lines);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.ArrayNewSpecific));
    }

    [Fact]
    public void ObjectCreationAllocatesThenRunsTheConstructor()
    {
        var ctor = Symbol(6, ".ctor", CsTypes.Void, [CsTypes.Int], isStatic: false);
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("New", ClassType("Foo", 5), [a], [],
            new BoundReturn(new BoundObjectCreation(ClassType("Foo", 5), ctor, [Read(a)])));
        var compiled = Compile(method);
        var calls = compiled.Fixups.Where(fixup => fixup.Kind == FixupKind.Call).Select(fixup => fixup.Value).ToList();
        Assert.Equal((long)Helper(ScriptRuntimeHelper.ObjectNew), calls[0]);
        Assert.Equal((long)0x100600, calls[1]);
    }

    [Fact]
    public void DoubleArithmeticUsesDoubleRegisters()
    {
        var d = Var(1, "d", CsTypes.Double, VariableKind.Parameter, 0);
        var method = Method("Scale", CsTypes.Double, [d], [], new BoundReturn(new BoundBinary(BinaryOp.Multiply, Read(d), Double(2.5), CsTypes.Double)));
        var lines = Listing(Compile(method));
        Assert.Contains("str d0, [sp]", lines);
        Assert.Contains("movz x9, #0x4004, lsl #48", lines);
        Assert.Contains("fmov d0, x9", lines);
        Assert.Contains("fmul d0, d1, d0", lines);
    }

    [Fact]
    public void FloatComparisonUsesOrderedConditions()
    {
        var f = Var(1, "f", CsTypes.Float, VariableKind.Parameter, 0);
        var method = Method("Less", CsTypes.Bool, [f], [], new BoundReturn(new BoundBinary(BinaryOp.Less, Read(f), Float(1.5f), CsTypes.Bool)));
        var lines = Listing(Compile(method));
        Assert.Contains("movz w9, #0x3fc0, lsl #16", lines);
        Assert.Contains("fmov s0, w9", lines);
        Assert.Contains("fcmp s1, s0", lines);
        Assert.Contains("cset w0, mi", lines);
    }

    [Fact]
    public void LongConstantIsBuiltFromFourChunks()
    {
        var x = Var(1, "x", CsTypes.Long, VariableKind.Local, 0);
        var method = Method("Big", CsTypes.Long, [], [x], new BoundLocalDeclaration(x, Long(0x1234567890ABCDEF)), new BoundReturn(Read(x)));
        var lines = Listing(Compile(method));
        Assert.Contains("movz x0, #0xcdef", lines);
        Assert.Contains("movk x0, #0x90ab, lsl #16", lines);
        Assert.Contains("movk x0, #0x5678, lsl #32", lines);
        Assert.Contains("movk x0, #0x1234, lsl #48", lines);
    }

    [Fact]
    public void SwitchComparesEachLabelAndFallsBackToDefault()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("Sw", CsTypes.Int, [a], [],
            new BoundSwitch(2, Read(a), [new BoundSwitchSection([Int(1)], false, [new BoundBreak(2)]), new BoundSwitchSection([], true, [new BoundReturn(Int(9))])]),
            new BoundReturn(Int(0)));
        var compiled = Compile(method);
        var lines = Listing(compiled);
        Assert.Contains("cmp w0, w1", lines);
        Assert.Contains(lines, line => line.StartsWith("b.eq "));
        Assert.Contains("movz w0, #0x9", lines);
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void StringLiteralLoadsItsSlot()
    {
        var method = Method("Str", StringType, [], [], new BoundReturn(new BoundLiteral(StringType, "hi")));
        var compiled = Compile(method);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.PageAddress && fixup.Value == 0x400000 + 2 * 8);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.LoadPageOffset && fixup.Value == 0x400000 + 2 * 8);
    }

    [Fact]
    public void ReferenceArgumentIsBoxedThroughTheValueBoxHelper()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("Box", ObjectType, [a], [], new BoundReturn(new BoundConversion(Read(a), ConversionKind.Box, ObjectType)));
        var compiled = Compile(method);
        Assert.Contains("add x1, sp, #8", Listing(compiled));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.ValueBox));
    }

    [Fact]
    public void ThrowRaisesThroughTheRaiseHelper()
    {
        var method = Method("Throw", CsTypes.Void, [], [], new BoundThrow(new BoundObjectCreation(ClassType("Ex", 6), null, [])));
        var compiled = Compile(method);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.RaiseException));
    }

    [Fact]
    public void OriginalCallGoesToTheTrampolineFixup()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Instance("Hook", CsTypes.Int, [a], [],
            new BoundReturn(new BoundOriginalCall(Symbol(7, "Update", CsTypes.Int, [CsTypes.Int], isStatic: false), [Read(a)])));
        var compiled = Compile(method);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.CallOriginal);
        Assert.DoesNotContain(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100700);
        Assert.Contains("mov x2, x11", Listing(compiled));
    }

    [Fact]
    public void TryIsRefused()
    {
        var method = Method("Guarded", CsTypes.Void, [], [], new BoundTry(new BoundBlock([]), [], null));
        Assert.Equal("try, catch and finally are not supported: an exception cannot unwind through compiled code yet", Failure(method));
    }

    [Fact]
    public void TryWithFinallyIsRefusedToo()
    {
        var method = Method("Guarded", CsTypes.Void, [], [], new BoundTry(new BoundBlock([]), [], new BoundBlock([])));
        Assert.StartsWith("try, catch and finally are not supported", Failure(method));
    }

    [Fact]
    public void StringConcatenationCallsConcatOncePerExtraPart()
    {
        var a = Var(1, "a", StringType, VariableKind.Parameter, 0);
        var concat = Symbol(5, "Concat", StringType, [StringType, StringType]);
        var parts = new BoundExpression[] { Read(a), new BoundLiteral(StringType, "b"), new BoundLiteral(StringType, "c") };
        var method = Method("Join", StringType, [a], [], new BoundReturn(new BoundStringConcat(parts, StringType) { ConcatMethod = concat }));
        var compiled = Compile(method);
        Assert.Equal(2, compiled.Fixups.Count(fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100000 + 5 * 0x100));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void StringConcatenationWithoutConcatMethodIsRefused()
    {
        var method = Method("Concat", StringType, [], [], new BoundReturn(new BoundStringConcat([new BoundLiteral(StringType, "a"), new BoundLiteral(StringType, "b")], StringType)));
        Assert.Equal("string concatenation has no String.Concat method", Failure(method));
    }

    [Fact]
    public void ToStringOfValueTypePassesItsAddressAsThis()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var toString = Symbol(9, "ToString", StringType, [], isStatic: false);
        var method = Method("Text", StringType, [a], [], new BoundReturn(new BoundConversion(Read(a), ConversionKind.ToString, StringType) { ToStringMethod = toString }));
        var compiled = Compile(method);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100000 + 9 * 0x100);
        Assert.Contains(Listing(compiled), line => line.StartsWith("add x0, sp,"));
        Assert.DoesNotContain(Listing(compiled), line => line.StartsWith("blr"));
    }

    [Fact]
    public void ToStringOfReferenceDispatchesVirtuallyAndKeepsNullAsNull()
    {
        var o = Var(1, "o", ObjectType, VariableKind.Parameter, 0);
        var toString = Symbol(9, "ToString", StringType, [], isStatic: false, isVirtual: true);
        var method = Method("Text", StringType, [o], [], new BoundReturn(new BoundConversion(Read(o), ConversionKind.ToString, StringType) { ToStringMethod = toString }));
        var compiled = Compile(method);
        Assert.Contains(Listing(compiled), line => line.StartsWith("blr"));
        Assert.Contains(Listing(compiled), line => line.StartsWith("cbz x0,"));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void IntegerDivisionChecksTheDivisorForZero()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Int, VariableKind.Parameter, 1);
        var method = Method("Div", CsTypes.Int, [a, b], [], new BoundReturn(new BoundBinary(BinaryOp.Divide, Read(a), Read(b), CsTypes.Int)));
        var compiled = Compile(method);
        Assert.Contains(Listing(compiled), line => line.StartsWith("cbz w0,"));
        Assert.Contains(Listing(compiled), line => line.StartsWith("sdiv w0, w1, w0"));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.ExceptionFromNameMessage));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void IntegerRemainderChecksTheDivisorForZero()
    {
        var a = Var(1, "a", CsTypes.Long, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Long, VariableKind.Parameter, 1);
        var method = Method("Rem", CsTypes.Long, [a, b], [], new BoundReturn(new BoundBinary(BinaryOp.Remainder, Read(a), Read(b), CsTypes.Long)));
        var compiled = Compile(method);
        Assert.Contains(Listing(compiled), line => line.StartsWith("cbz x0,"));
        Assert.Contains(Listing(compiled), line => line.StartsWith("sdiv x2, x1, x0"));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void DoubleRemainderCallsFmodThroughTheRuntime()
    {
        var a = Var(1, "a", CsTypes.Double, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Double, VariableKind.Parameter, 1);
        var compiled = Compile(Method("DRem", CsTypes.Double, [a, b], [], new BoundReturn(new BoundBinary(BinaryOp.Remainder, Read(a), Read(b), CsTypes.Double))));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.Fmod));
        Assert.Contains(Listing(compiled), line => line == "fmov d2, d0");
        Assert.Contains(Listing(compiled), line => line == "fmov d1, d2");
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void FloatRemainderCallsFmodfThroughTheRuntime()
    {
        var a = Var(1, "a", CsTypes.Float, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Float, VariableKind.Parameter, 1);
        var compiled = Compile(Method("FRem", CsTypes.Float, [a, b], [], new BoundReturn(new BoundBinary(BinaryOp.Remainder, Read(a), Read(b), CsTypes.Float))));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.Fmodf));
        Assert.Contains(Listing(compiled), line => line == "fmov s2, s0");
        Assert.Contains(Listing(compiled), line => line == "fmov s1, s2");
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void FloatDivisionIsNotChecked()
    {
        var a = Var(1, "a", CsTypes.Double, VariableKind.Parameter, 0);
        var b = Var(2, "b", CsTypes.Double, VariableKind.Parameter, 1);
        var method = Method("FDiv", CsTypes.Double, [a, b], [], new BoundReturn(new BoundBinary(BinaryOp.Divide, Read(a), Read(b), CsTypes.Double)));
        var compiled = Compile(method);
        Assert.DoesNotContain(Listing(compiled), line => line.StartsWith("cbz"));
        Assert.Contains(Listing(compiled), line => line.StartsWith("fdiv d0, d1, d0"));
    }

    [Fact]
    public void RefArgumentPassesTheAddressOfTheVariable()
    {
        var x = Var(1, "x", CsTypes.Int);
        var byRef = new MethodSymbol(9, 3, "Out", true, false, false, CsTypes.Void, [CsTypes.Int], [true], null);
        var method = Method("Caller", CsTypes.Void, [], [x],
            new BoundLocalDeclaration(x, null),
            new BoundExpressionStatement(new BoundCall(null, byRef, [new BoundVariableAccess(x)], CallKind.Static)));
        var compiled = Compile(method);
        Assert.Contains(Listing(compiled), line => line is "mov x0, sp" or "add x0, sp, #0");
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100000 + 9 * 0x100);
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void RefArgumentToArrayElementUsesTheElementAddress()
    {
        var array = Var(1, "items", ArrayOf(CsTypes.Int), VariableKind.Parameter, 0);
        var byRef = new MethodSymbol(9, 3, "Out", true, false, false, CsTypes.Void, [CsTypes.Int], [true], null);
        var method = Method("Caller", CsTypes.Void, [array], [],
            new BoundExpressionStatement(new BoundCall(null, byRef, [new BoundArrayElement(Read(array), Int(2))], CallKind.Static)));
        var compiled = Compile(method);
        Assert.Contains(Listing(compiled), line => line == "mov x0, x9");
        Assert.Contains(Listing(compiled), line => line.StartsWith("b.hs"));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100000 + 9 * 0x100);
    }

    [Fact]
    public void RefArgumentMustBeAVariableFieldOrElement()
    {
        var byRef = new MethodSymbol(9, 3, "Out", true, false, false, CsTypes.Void, [CsTypes.Int], [true], null);
        var method = Method("Caller", CsTypes.Void, [], [], new BoundExpressionStatement(new BoundCall(null, byRef, [Int(1)], CallKind.Static)));
        Assert.Equal("ref and out arguments must be a variable, a field or an array element", Failure(method));
    }

    [Fact]
    public void ByRefParameterReadsThroughItsPointer()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0) with { ByRef = true };
        var method = Method("Read", CsTypes.Int, [a], [], new BoundReturn(Read(a)));
        var compiled = Compile(method);
        Assert.Contains(Listing(compiled), line => line.StartsWith("ldr w0, [x9"));
        AssertBranchTargetsInside(compiled);
    }

    [Fact]
    public void ScriptMethodCallUsesTheScriptCallFixup()
    {
        var helper = new MethodSymbol(-1, -1, "Helper", true, false, false, CsTypes.Int, [CsTypes.Int], [false], null) { ScriptMethod = 2 };
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var method = Method("Caller", CsTypes.Int, [a], [], new BoundReturn(new BoundCall(null, helper, [Read(a)], CallKind.Static)));
        var compiled = Compile(method);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.CallScript && fixup.Value == 2);
        Assert.DoesNotContain(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call);
    }

    [Fact]
    public void TypeOfLoadsTheClassThenItsSystemTypeObject()
    {
        var method = Method("Kind", ObjectType, [], [], new BoundReturn(new BoundTypeOf(CsTypes.Int, ObjectType)));
        var compiled = Compile(method);
        var calls = compiled.Fixups.Where(fixup => fixup.Kind == FixupKind.Call).Select(fixup => fixup.Value).ToList();
        Assert.Equal([(long)Helper(ScriptRuntimeHelper.ClassGetType), (long)Helper(ScriptRuntimeHelper.TypeGetObject)], calls);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.LoadPageOffset);
    }

    [Fact]
    public void FieldsOfNewScriptClassesAreRefused()
    {
        var field = new FieldSymbol(-1, -1, "hp", CsTypes.Int, false, 0);
        var method = Instance("Read", CsTypes.Int, [], [], new BoundReturn(new BoundFieldAccess(new BoundThis(ClassType("Foo", 5)), field)));
        Assert.StartsWith("field hp of a new script class is not supported", Failure(method));
    }

    [Fact]
    public void FrameTooLargeIsRefused()
    {
        var locals = Enumerable.Range(0, 600).Select(i => Var(100 + i, "v" + i, CsTypes.Int, VariableKind.Local, i)).ToList();
        var method = Method("Big", CsTypes.Void, [], locals, locals.Select(l => (BoundStatement)new BoundLocalDeclaration(l, null)).ToArray());
        var result = CodeGenerator.Emit(method, new FakeScriptRuntime(), new EmitOptions { MaxFrameBytes = 1024 });
        Assert.False(result.IsOk);
        Assert.StartsWith("frame of", result.Error);
    }
}
