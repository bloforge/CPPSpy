namespace CppSpy.Core.Scripting.Binding;

public sealed record PropertySymbol(int PropertyIndex, int DeclaringType, string Name, CsType Type, MethodSymbol? Getter, MethodSymbol? Setter);
