namespace CppSpy.Core.Analysis;

public static class HookKindExtensions
{
    public static bool UsesCave(this HookKind kind) => kind is HookKind.Custom or HookKind.Scale or HookKind.Argument or HookKind.CSharp;
}
