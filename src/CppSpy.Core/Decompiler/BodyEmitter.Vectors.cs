using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private Expr? VectorConstructor(Pack pack, CsType expected)
    {
        if (expected.Ref is not { TypeDef: >= 0, Code: Et.ValueType, Args.Length: 0 } typeRef) return null;
        var layout = _m.Layout(typeRef);
        if (layout.IsEnum || layout.Instance.Count is < 2 or > 4 || Sibling(typeRef.TypeDef, ".ctor", layout.Instance.Count) is not { } constructor) return null;
        if (!LanesMatchConstructor(layout.Instance, layout.Size, _m.Sig(constructor).Params, pack.Lanes.Count)) return null;
        var lanes = pack.Lanes.Take(layout.Instance.Count).ToList();
        return CopiedStruct(lanes, layout, typeRef.TypeDef) ?? new NewValue(expected, constructor, -1, lanes);
    }

    private Expr? CopiedStruct(List<Expr> lanes, TypeLayout layout, int typeDef)
    {
        if (lanes[0] is not FieldAccess { Object: var source }) return null;
        for (int i = 0; i < lanes.Count; i++)
            if (lanes[i] is not FieldAccess field || field.FieldIndex != layout.Instance[i].FieldIndex || !field.Object.Equals(source)) return null;
        return TypeOf(source).Ref is { TypeDef: var sourceType, Code: Et.ValueType } && sourceType == typeDef ? source : null;
    }

    private bool ZeroStruct(Pack pack, CsType expected)
    {
        if (expected.Ref is not { TypeDef: >= 0, IsValueType: true } typeRef || 4 * pack.Lanes.Count != _m.Layout(typeRef).Size) return false;
        return pack.Lanes.All(lane => (lane is FConst { Value: 0 } zero && !double.IsNegative(zero.Value)) || lane is Const { Value: 0 });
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

    private bool TryWritePackStore(StoreStmt store)
    {
        if (_cpp || Simplify.Fold(store.Value) is not Pack pack || TypeOf(store.Address) is not { Ref: { TypeDef: >= 0, IsValueType: true } typeRef } type) return false;
        var layout = _m.Layout(typeRef);
        bool whole = store.Bytes == layout.Size;
        if (whole && (VectorConstructor(pack, type) is not null || ZeroStruct(pack, type))) return false;
        var targets = new List<Expr>();
        if (LanesMatchFields(layout.Instance, store.Bytes, pack.Lanes.Count))
            for (int i = 0; i < store.Bytes / 4; i++) targets.Add(new FieldAccess(store.Address, layout.Instance[i].FieldIndex, 4));
        else if (whole) return false;
        else if (!SpannedFloats(store, pack.Lanes.Count, targets))
        {
            if (_compileSafe) WriteUnsupportedStatement($"packed store ({store.Bytes} bytes)");
            else _sb.Line("/* packed store: " + IrPrinter.Expr(pack).Replace("*/", "* /") + " */");
            return true;
        }
        for (int i = 0; i < targets.Count; i++)
            WriteStore(new StoreStmt(targets[i], pack.Lanes[i], 4, true) { IsLValue = true, Addr = store.Addr, Block = store.Block });
        return true;
    }

    private bool SpannedFloats(StoreStmt store, int lanes, List<Expr> targets)
    {
        if (store.Address is not FieldAccess field || store.Bytes % 4 != 0 || store.Bytes / 4 > lanes) return false;
        if (TypeOf(field.Object).Ref is not { TypeDef: >= 0 } ownerRef) return false;
        var owner = _m.Layout(ownerRef);
        if (owner.Instance.Find(slot => slot.FieldIndex == field.FieldIndex) is not { } start) return false;
        var leaves = new List<(Expr Target, int Offset)>();
        FloatLeaves(field.Object, owner, 0, start.Offset, start.Offset + store.Bytes, leaves, 0);
        leaves.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        if (!LeavesCoverLanes(leaves.Select(leaf => leaf.Offset).ToList(), start.Offset, store.Bytes)) return false;
        targets.AddRange(leaves.Select(leaf => leaf.Target));
        return true;
    }

    private void FloatLeaves(Expr container, TypeLayout layout, int baseOffset, int start, int end, List<(Expr Target, int Offset)> leaves, int depth)
    {
        if (depth > 3) return;
        foreach (var slot in layout.Instance)
        {
            int offset = baseOffset + slot.Offset;
            if (offset >= end || offset + Math.Max(slot.Size, 1) <= start) continue;
            var access = new FieldAccess(container, slot.FieldIndex, Math.Max(slot.Size, 1));
            if (slot.Type.Code == Et.R4 && slot.Size == 4) leaves.Add((access, offset));
            else if (slot.Type is { Code: Et.ValueType, TypeDef: >= 0 } && _m.Layout(slot.Type) is { IsEnum: false } inner) FloatLeaves(access, inner, offset, start, end, leaves, depth + 1);
            else leaves.Add((access, -1));
        }
    }

    internal static bool LeavesCoverLanes(List<int> offsets, int start, int bytes)
    {
        if (offsets.Count != bytes / 4) return false;
        for (int i = 0; i < offsets.Count; i++)
            if (offsets[i] != start + 4 * i) return false;
        return true;
    }

    internal static bool LanesMatchFields(List<FieldSlot> fields, int bytes, int lanes)
    {
        int count = bytes / 4;
        if (bytes % 4 != 0 || count == 0 || count > lanes || count > fields.Count) return false;
        for (int i = 0; i < count; i++)
            if (fields[i].Offset != 4 * i || fields[i].Type.Code != Et.R4) return false;
        return true;
    }
}
