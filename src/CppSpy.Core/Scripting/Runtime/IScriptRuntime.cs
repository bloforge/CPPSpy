using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Runtime;

public interface IScriptRuntime
{
    Il2CppProgram Program { get; }

    Result<ulong> MethodAddress(int methodIndex);

    Result<ulong> MethodInfoSlot(int methodIndex);

    Result<ulong> GenericMethodAddress(int specIndex);

    Result<ulong> GenericMethodInfoSlot(int specIndex);

    Result<ulong> TypeInfoSlot(TypeRef type);

    Result<ulong> StringLiteralSlot(int literalIndex);

    Result<int> StringLiteralIndex(string text);

    Result<ulong> StringLiteralSlot(string text);

    Result<int> FieldOffset(int fieldIndex);

    Result<int> StaticFieldsOffset();

    Result<int> VirtualEntryOffset(int methodIndex);

    Result<int> InterfaceEntryOffset(int implementingTypeIndex, int methodIndex);

    Result<ScriptValueLayout> ValueTypeLayout(TypeRef type);

    Result<ulong> RuntimeHelper(ScriptRuntimeHelper helper);

    Result<RuntimeLookup> PlanClassLookup(int typeIndex) => Result<RuntimeLookup>.Fail("runtime lookup is not available");

    Result<RuntimeLookup> PlanMethodLookup(int methodIndex) => Result<RuntimeLookup>.Fail("runtime lookup is not available");

    Result<RuntimeLookup> PlanIcallLookup(string name) => Result<RuntimeLookup>.Fail("runtime lookup is not available");

    ulong? MetadataInitializer => null;

    Result<int> FieldOffset(TypeRef instance, int fieldIndex) => Result<int>.Fail("generic instance layout is not available");

    Result<RuntimeLookup> PlanStaticDataLookup(int typeIndex) => Result<RuntimeLookup>.Fail("runtime lookup is not available");

    Result<RuntimeLookup> PlanInstanceMethodLookup(TypeRef instance, int methodIndex) => Result<RuntimeLookup>.Fail("runtime lookup is not available");
}
