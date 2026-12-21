using System.Text;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Runtime;
using static CppSpy.Core.Tests.ScriptEmitFixtures;

namespace CppSpy.Core.Tests;

internal sealed class NoStaticOffsetRuntime(IScriptRuntime inner) : IScriptRuntime
{
    public Il2CppProgram Program => inner.Program;

    public Result<ulong> MethodAddress(int methodIndex) => inner.MethodAddress(methodIndex);

    public Result<ulong> MethodInfoSlot(int methodIndex) => inner.MethodInfoSlot(methodIndex);

    public Result<ulong> GenericMethodAddress(int specIndex) => inner.GenericMethodAddress(specIndex);

    public Result<ulong> GenericMethodInfoSlot(int specIndex) => inner.GenericMethodInfoSlot(specIndex);

    public Result<ulong> TypeInfoSlot(TypeRef type) => inner.TypeInfoSlot(type);

    public Result<ulong> StringLiteralSlot(int literalIndex) => inner.StringLiteralSlot(literalIndex);

    public Result<int> StringLiteralIndex(string text) => inner.StringLiteralIndex(text);

    public Result<ulong> StringLiteralSlot(string text) => inner.StringLiteralSlot(text);

    public Result<int> FieldOffset(int fieldIndex) => inner.FieldOffset(fieldIndex);

    public Result<int> StaticFieldsOffset() => Result<int>.Fail("static field table offset is not known for this build");

    public Result<int> VirtualEntryOffset(int methodIndex) => inner.VirtualEntryOffset(methodIndex);

    public Result<int> InterfaceEntryOffset(int implementingTypeIndex, int methodIndex) => inner.InterfaceEntryOffset(implementingTypeIndex, methodIndex);

    public Result<ScriptValueLayout> ValueTypeLayout(TypeRef type) => inner.ValueTypeLayout(type);

    public Result<ulong> RuntimeHelper(ScriptRuntimeHelper helper) => inner.RuntimeHelper(helper);
}

internal sealed class UnreferencedMethodRuntime(IScriptRuntime inner, RuntimeLookup? lookup = null) : IScriptRuntime
{
    public Il2CppProgram Program => inner.Program;

    public Result<ulong> MethodAddress(int methodIndex) => inner.MethodAddress(methodIndex);

    public Result<ulong> MethodInfoSlot(int methodIndex) =>
        methodIndex == 5 ? Result<ulong>.Fail("method is not referenced by the game") : inner.MethodInfoSlot(methodIndex);

    public Result<ulong> GenericMethodAddress(int specIndex) => inner.GenericMethodAddress(specIndex);

    public Result<ulong> GenericMethodInfoSlot(int specIndex) => inner.GenericMethodInfoSlot(specIndex);

    public Result<ulong> TypeInfoSlot(TypeRef type) => inner.TypeInfoSlot(type);

    public Result<ulong> StringLiteralSlot(int literalIndex) => inner.StringLiteralSlot(literalIndex);

    public Result<int> StringLiteralIndex(string text) => inner.StringLiteralIndex(text);

    public Result<ulong> StringLiteralSlot(string text) => inner.StringLiteralSlot(text);

    public Result<int> FieldOffset(int fieldIndex) => inner.FieldOffset(fieldIndex);

    public Result<int> StaticFieldsOffset() => inner.StaticFieldsOffset();

    public Result<int> VirtualEntryOffset(int methodIndex) => inner.VirtualEntryOffset(methodIndex);

    public Result<int> InterfaceEntryOffset(int implementingTypeIndex, int methodIndex) => inner.InterfaceEntryOffset(implementingTypeIndex, methodIndex);

    public Result<ScriptValueLayout> ValueTypeLayout(TypeRef type) => inner.ValueTypeLayout(type);

    public Result<ulong> RuntimeHelper(ScriptRuntimeHelper helper) => inner.RuntimeHelper(helper);

    public Result<RuntimeLookup> PlanMethodLookup(int methodIndex) => Result<RuntimeLookup>.Ok(lookup ?? new RuntimeLookup(
        [
            new RuntimeLookupStep(ScriptRuntimeHelper.GetCorlib, []),
            new RuntimeLookupStep(ScriptRuntimeHelper.ClassIsAssignableFrom, [RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(0), RuntimeLookupArgument.Integer(7)]),
        ],
        ["String"]));
}

internal sealed class RecordingDataArea : IScriptDataArea
{
    public List<byte[]> Items { get; } = [];

    public ulong Add(byte[] bytes, int alignment)
    {
        Items.Add(bytes);
        return 0x600000UL + (ulong)Items.Count * 0x100;
    }
}

public class CodeGeneratorLookupTests
{
    private static BoundMethod CallUnreferenced()
    {
        var a = Var(1, "a", CsTypes.Int, VariableKind.Parameter, 0);
        var target = Symbol(5, "Missing", CsTypes.Int, [CsTypes.Int]);
        return Method("Caller", CsTypes.Int, [a], [], new BoundReturn(new BoundCall(null, target, [Read(a)], CallKind.Static)));
    }

    [Fact]
    public void MissingMethodInfoIsLookedUpBeforeTheArgumentsAreLoaded()
    {
        var data = new RecordingDataArea();
        var runtime = new UnreferencedMethodRuntime(new FakeScriptRuntime());
        var result = CodeGenerator.Emit(CallUnreferenced(), runtime, new EmitOptions { Data = data });
        Assert.True(result.IsOk, result.Error);
        var compiled = result.Value!;
        int lookupCall = compiled.Fixups.ToList().FindIndex(fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.GetCorlib));
        int methodCall = compiled.Fixups.ToList().FindIndex(fixup => fixup.Kind == FixupKind.Call && fixup.Value == 0x100000 + 5 * 0x100);
        Assert.True(lookupCall >= 0 && methodCall > lookupCall);
        Assert.Contains(Listing(compiled), line => line.StartsWith("cbnz x0,"));
        Assert.Contains(Listing(compiled), line => line.StartsWith("ldr x11, [sp,"));
        Assert.Contains(data.Items, bytes => Encoding.UTF8.GetString(bytes) == "String\0");
        Assert.Contains(data.Items, bytes => bytes.Length == 8 && bytes.All(b => b == 0));
        AssertFixupsFitTheCode(compiled);
    }

    [Fact]
    public void MissingMethodInfoIsRefusedWithoutADataArea()
    {
        var runtime = new UnreferencedMethodRuntime(new FakeScriptRuntime());
        var result = CodeGenerator.Emit(CallUnreferenced(), runtime, new EmitOptions());
        Assert.False(result.IsOk);
        Assert.Equal("method is not referenced by the game", result.Error);
    }

    [Fact]
    public void PointerArgumentIsAddressedPcRelative()
    {
        var lookup = new RuntimeLookup([new RuntimeLookupStep(ScriptRuntimeHelper.ClassFromType, [RuntimeLookupArgument.Pointer(0x123400)])], []);
        var runtime = new UnreferencedMethodRuntime(new FakeScriptRuntime(), lookup);
        var result = CodeGenerator.Emit(CallUnreferenced(), runtime, new EmitOptions { Data = new RecordingDataArea() });
        Assert.True(result.IsOk, result.Error);
        var compiled = result.Value!;
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.PageAddress && fixup.Value == 0x123400);
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.PageOffset && fixup.Value == 0x123400);
    }

    [Fact]
    public void OverloadLookupSearchesTheClassMethodsForItsToken()
    {
        var lookup = new RuntimeLookup([new RuntimeLookupStep(ScriptRuntimeHelper.ClassFromType, [RuntimeLookupArgument.Pointer(0x123400)])], [], 0x06000009u);
        var runtime = new UnreferencedMethodRuntime(new FakeScriptRuntime(), lookup);
        var data = new RecordingDataArea();
        var result = CodeGenerator.Emit(CallUnreferenced(), runtime, new EmitOptions { Data = data });
        Assert.True(result.IsOk, result.Error);
        var compiled = result.Value!;
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.ClassGetMethods));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.MethodGetToken));
        var lines = Listing(compiled);
        Assert.Contains("str xzr, [x9]", lines);
        Assert.Contains("mov x1, x9", lines);
        Assert.Contains("cmp w0, w1", lines);
        Assert.Contains(lines, line => line.StartsWith("b.ne ", StringComparison.Ordinal));
        Assert.Contains(data.Items, bytes => bytes.Length == 24 && bytes.All(b => b == 0));
        AssertFixupsFitTheCode(compiled);
    }

    [Fact]
    public void PreviousResultIsCopiedBeforeAnArgumentOverwritesX0()
    {
        var lookup = new RuntimeLookup(
            [
                new RuntimeLookupStep(ScriptRuntimeHelper.GetCorlib, []),
                new RuntimeLookupStep(ScriptRuntimeHelper.ClassIsAssignableFrom, [RuntimeLookupArgument.Text(0), RuntimeLookupArgument.Previous]),
            ],
            ["String"]);
        var runtime = new UnreferencedMethodRuntime(new FakeScriptRuntime(), lookup);
        var result = CodeGenerator.Emit(CallUnreferenced(), runtime, new EmitOptions { Data = new RecordingDataArea() });
        Assert.True(result.IsOk, result.Error);
        var lines = Listing(result.Value!);
        int copy = lines.IndexOf("mov x1, x0");
        Assert.True(copy >= 0);
        Assert.True(Array.FindIndex(lines, line => line.StartsWith("adrp x0,", StringComparison.Ordinal)) > copy);
    }

    [Fact]
    public void StaticFieldWithoutAnOffsetUsesTheRuntimeStaticData()
    {
        var stat = new FieldSymbol(3, 5, "count", CsTypes.Int, true, 0);
        var method = Method("StaticRead", CsTypes.Int, [], [], new BoundReturn(new BoundFieldAccess(null, stat)));
        var result = CodeGenerator.Emit(method, new NoStaticOffsetRuntime(new FakeScriptRuntime()), new EmitOptions());
        Assert.True(result.IsOk, result.Error);
        var compiled = result.Value!;
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.ClassGetStaticFieldData));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.RuntimeClassInit));
        Assert.DoesNotContain("ldr x0, [x0, #0xb8]", Listing(compiled));
    }

    private static void AssertFixupsFitTheCode(CompiledMethod compiled)
    {
        Assert.All(compiled.Fixups, fixup => Assert.InRange(fixup.WordIndex, 0, compiled.Words.Length - 1));
    }
}
