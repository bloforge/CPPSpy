namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private bool TryWriteCompoundStore(StoreStmt storeStmt)
    {
        if (!CompoundAssignment.TryMatch(storeStmt.Address, storeStmt.Value, out var op, out var operand)) return false;
        var type = TypeOf(storeStmt.Address);
        if (!IsCompoundType(type, storeStmt.Value is FBin)) return false;
        if (storeStmt.Address is FieldAccess targetField) WriteFieldAccess(targetField, target: true);
        else WriteExpr(storeStmt.Address, PrecPrimary);
        WriteCompoundTail(op, operand, type);
        _sb.Line(";");
        return true;
    }

    private bool TryWriteCompoundAssign(Assign assign)
    {
        if (!CompoundAssignment.TryMatch(new VarRef(assign.Dst), assign.Value, out var op, out var operand)) return false;
        var type = TypeOfVar(assign.Dst);
        if (!IsCompoundType(type, assign.Value is FBin)) return false;
        WriteVariable(assign.Dst);
        WriteCompoundTail(op, operand, type);
        _sb.Line(";");
        return true;
    }

    private void WriteCompoundTail(string op, Expr operand, CsType type)
    {
        if (type.Kind == CsKind.Int && operand is Const { Value: 1 } && op is "+=" or "-=")
        {
            _sb.Write(op == "+=" ? "++" : "--");
            return;
        }
        _sb.Write($" {op} ");
        WriteCoerced(operand, type);
    }

    private static bool IsCompoundType(CsType type, bool isFloat) =>
        isFloat ? type.Kind is CsKind.Float or CsKind.Double : type.Kind == CsKind.Int;
}
