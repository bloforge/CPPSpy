namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private bool IsStringEquality(CallExpr call)
    {
        if (call.Target is not ManagedTarget { MethodIndex: var methodIndex }) return false;
        var method = _p.Methods[methodIndex];
        return method.Name == "op_Equality" && method.IsStatic && _m.IsSystemType(method.TypeIndex, "String");
    }
}
