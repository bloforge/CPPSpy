namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private void WriteNullCoalesce(Expr value, Expr fallback)
    {
        WriteExpr(value, PrecPrimary);
        _sb.Write(" ?? ");
        WriteExpr(fallback, PrecCondOr);
    }
}
