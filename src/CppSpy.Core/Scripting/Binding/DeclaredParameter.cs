namespace CppSpy.Core.Scripting.Binding;

internal sealed record DeclaredParameter(string Name, CsType Type, bool ByRef)
{
    public OptionalValue? Default { get; init; }
}
