namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private bool IsStringConcat(int methodIndex, int argCount)
    {
        var method = _p.Methods[methodIndex];
        if (method.Name != "Concat" || !method.IsStatic || !_m.IsSystemType(method.TypeIndex, "String")) return false;
        var parameters = _m.Sig(methodIndex).Params;
        return parameters.Length == argCount && StringConcat.IsOperandList(method.Name, parameters.Select(parameter => _m.ToCs(parameter.Type).Name).ToList());
    }

    private void WriteStringConcat(IReadOnlyList<Expr> args)
    {
        for (int i = 0; i < args.Count; i++)
        {
            if (i > 0) _sb.Write(" + ");
            if (args[i] is Const { Value: 0 }) _sb.Write("null");
            else WriteExpr(args[i], i == 0 ? PrecAdd : PrecAdd + 1);
        }
    }
}
