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
}
