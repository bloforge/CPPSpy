using System.Buffers.Binary;
using CppSpy.Core;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Tests;

internal sealed class FakeScriptRuntime : IScriptRuntime
{
    public ulong? MetadataInitializer { get; init; }

    public Func<string, Result<ulong>>? Literals { get; init; }

    public Il2CppProgram Program => null!;

    public Result<ulong> MethodAddress(int methodIndex) => Result<ulong>.Ok(0x100000UL + (ulong)methodIndex * 0x100);

    public Result<ulong> MethodInfoSlot(int methodIndex) => Result<ulong>.Ok(0x200000UL + (ulong)methodIndex * 8);

    public Result<ulong> GenericMethodAddress(int specIndex) => Result<ulong>.Ok(0x180000UL + (ulong)specIndex * 0x100);

    public Result<ulong> GenericMethodInfoSlot(int specIndex) => Result<ulong>.Ok(0x280000UL + (ulong)specIndex * 8);

    public Result<ulong> TypeInfoSlot(TypeRef type) => Result<ulong>.Ok(0x300000UL + (ulong)type.Code * 8 + (ulong)(type.TypeDef + 1) * 0x1000);

    public Result<ulong> StringLiteralSlot(int literalIndex) => Result<ulong>.Ok(0x400000UL + (ulong)literalIndex * 8);

    public Result<int> StringLiteralIndex(string text) => Result<int>.Ok(text.Length);

    public Result<ulong> StringLiteralSlot(string text) => Literals?.Invoke(text) ?? Result<ulong>.Ok(0x400000UL + (ulong)text.Length * 8);

    public Result<int> FieldOffset(int fieldIndex) => Result<int>.Ok(16 + fieldIndex * 8);

    public Result<int> StaticFieldsOffset() => Result<int>.Ok(0xB8);

    public Result<int> VirtualEntryOffset(int methodIndex) => Result<int>.Ok(0x200 + methodIndex * 16);

    public Result<int> InterfaceEntryOffset(int implementingTypeIndex, int methodIndex) => Result<int>.Ok(0x300 + methodIndex * 16);

    public Result<ScriptValueLayout> ValueTypeLayout(TypeRef type) => type.TypeDef switch
    {
        40 => Result<ScriptValueLayout>.Ok(new ScriptValueLayout(12, 4, true) { HomogeneousCount = 3, HomogeneousSize = 4 }),
        41 => Result<ScriptValueLayout>.Ok(new ScriptValueLayout(12, 4, true)),
        42 => Result<ScriptValueLayout>.Ok(new ScriptValueLayout(24, 8, true)),
        _ => Result<ScriptValueLayout>.Ok(new ScriptValueLayout(8, 8, true)),
    };

    public Result<ulong> RuntimeHelper(ScriptRuntimeHelper helper) => Result<ulong>.Ok(0x500000UL + (ulong)helper * 0x10);
}

internal static class ScriptEmitFixtures
{
    public static readonly ulong HelperBase = 0x500000UL;

    public static ulong Helper(ScriptRuntimeHelper helper) => HelperBase + (ulong)helper * 0x10;

    public static BoundVariable Var(int id, string name, CsType type, VariableKind kind = VariableKind.Local, int index = 0) =>
        new(id, name, type, kind, index);

    public static BoundMethod Method(string name, CsType returnType, IReadOnlyList<BoundVariable> parameters, IReadOnlyList<BoundVariable> locals, params BoundStatement[] body) =>
        new(name, new NewMethodTarget(-1, "Test", name), HookMode.Replace, true, returnType, parameters, locals, new BoundBlock(body));

    public static BoundMethod Instance(string name, CsType returnType, IReadOnlyList<BoundVariable> parameters, IReadOnlyList<BoundVariable> locals, params BoundStatement[] body) =>
        new(name, new ExistingMethodTarget(7), HookMode.Replace, false, returnType, parameters, locals, new BoundBlock(body));

    public static BoundLiteral Int(int value) => new(CsTypes.Int, value);

    public static BoundLiteral Bool(bool value) => new(CsTypes.Bool, value);

    public static BoundLiteral Long(long value) => new(CsTypes.Long, value);

    public static BoundLiteral Double(double value) => new(CsTypes.Double, value);

    public static BoundLiteral Float(float value) => new(CsTypes.Float, value);

    public static BoundVariableAccess Read(BoundVariable variable) => new(variable);

    public static MethodSymbol Symbol(int index, string name, CsType returnType, IReadOnlyList<CsType> parameters, bool isStatic = true, bool isVirtual = false) =>
        new(index, 3, name, isStatic, isVirtual, false, returnType, parameters, parameters.Select(_ => false).ToList(), null);

    public static CsType ClassType(string name, int typeDef) => new(CsTypeKind.Class, name, typeDef, new TypeRef { Code = Et.Class, TypeDef = typeDef }, null);

    public static CsType ArrayOf(CsType element) => new(CsTypeKind.Array, element.Name + "[]", -1, new TypeRef { Code = Et.SzArray, Element = element.Ref }, element);

    public static string[] Listing(CompiledMethod compiled)
    {
        var bytes = new byte[compiled.Words.Length * 4];
        for (int i = 0; i < compiled.Words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), compiled.Words[i]);
        return Arm64Body.Listing(bytes, 0).Split('\n').Select(line => line.Trim()).ToArray();
    }

    public static CompiledMethod Compile(BoundMethod method)
    {
        var result = CodeGenerator.Emit(method, new FakeScriptRuntime(), new EmitOptions());
        Assert.True(result.IsOk, result.Error);
        return result.Value!;
    }

    public static string Failure(BoundMethod method)
    {
        var result = CodeGenerator.Emit(method, new FakeScriptRuntime(), new EmitOptions());
        Assert.False(result.IsOk);
        return result.Error!;
    }
}
