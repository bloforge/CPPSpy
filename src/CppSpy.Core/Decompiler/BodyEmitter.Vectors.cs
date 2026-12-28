using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private NewValue? VectorConstructor(Pack pack, CsType expected)
    {
        if (expected.Ref is not { TypeDef: >= 0, Code: Et.ValueType, Args.Length: 0 } typeRef) return null;
        var layout = _m.Layout(typeRef);
        if (layout.IsEnum || layout.Instance.Count is < 2 or > 4 || Sibling(typeRef.TypeDef, ".ctor", layout.Instance.Count) is not { } constructor) return null;
        if (!LanesMatchConstructor(layout.Instance, layout.Size, _m.Sig(constructor).Params, pack.Lanes.Count)) return null;
        return new NewValue(expected, constructor, -1, pack.Lanes.Take(layout.Instance.Count).ToList());
    }

    internal static bool LanesMatchConstructor(List<FieldSlot> fields, int size, ParamSig[] parameters, int lanes)
    {
        if (fields.Count > lanes || size != 4 * fields.Count || parameters.Length != fields.Count) return false;
        for (int i = 0; i < fields.Count; i++)
        {
            if (fields[i].Offset != 4 * i || fields[i].Type.Code != Et.R4) return false;
            if (parameters[i] is not { ByRef: false, Type.Code: Et.R4 } || !string.Equals(parameters[i].Name, fields[i].Name, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}
