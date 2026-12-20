using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private IdiomLookup Idioms(List<Node> body) => new()
    {
        ListField = fieldIndex => IsListType(_p.Index.FieldOwner(fieldIndex)) ? RawFieldName(fieldIndex) : null,
        ListMethod = call => CalleeOf(call) is { } index && IsListType(_p.Methods[index].TypeIndex) ? _p.Methods[index].Name : null,
        ListCall = (fieldIndex, name, args) => Sibling(_p.Index.FieldOwner(fieldIndex), name, args.Count - 1) is { } sibling ? new CallExpr(new ManagedTarget(sibling), args) : null,
        IsArrayClear = call => CalleeOf(call) is { } index && _p.Methods[index] is { Name: "Clear", IsStatic: true } method && _m.IsSystemType(method.TypeIndex, "Array") && _m.Sig(index).Params.Length == 3,
    };

    private static int? CalleeOf(CallExpr call) => call.Target switch
    {
        ManagedTarget managed => managed.MethodIndex,
        VirtualTarget virtualTarget => virtualTarget.MethodIndex,
        _ => null,
    };

    private string RawFieldName(int fieldIndex) =>
        fieldIndex >= 0 && fieldIndex < _p.Meta.Fields.Length ? _p.Meta.GetString(_p.Meta.Fields[fieldIndex].NameIndex) : "";

    private bool IsListType(int typeDef) =>
        typeDef >= 0 && typeDef < _p.Types.Length && _p.Types[typeDef] is { Namespace: "System.Collections.Generic", RawName: "List`1" };

    private int? Sibling(int typeDef, string name, int parameterCount)
    {
        if (typeDef < 0 || typeDef >= _p.Meta.Types.Length) return null;
        var definition = _p.Meta.Types[typeDef];
        int? found = null;
        for (int index = definition.MethodStart; index < definition.MethodStart + definition.MethodCount && index < _p.Methods.Length; index++)
        {
            if (_p.Methods[index].Name != name || _p.Methods[index].IsStatic || _m.Sig(index).Params.Length != parameterCount) continue;
            if (found is not null) return null;
            found = index;
        }
        return found;
    }

    private bool TryWriteListCount(FieldAccess fieldAccess)
    {
        if (_cpp || !IsListType(_p.Index.FieldOwner(fieldAccess.FieldIndex)) || RawFieldName(fieldAccess.FieldIndex) != "_size") return false;
        int owner = _p.Index.FieldOwner(fieldAccess.FieldIndex);
        var definition = _p.Meta.Types[owner];
        for (int index = definition.MethodStart; index < definition.MethodStart + definition.MethodCount && index < _p.Methods.Length; index++)
        {
            if (_p.Methods[index].Name != "get_Count") continue;
            WriteExpr(fieldAccess.Object, PrecPrimary);
            _sb.Write(".");
            _sb.Ref("Count", RefKind.Method, index);
            return true;
        }
        return false;
    }
}
