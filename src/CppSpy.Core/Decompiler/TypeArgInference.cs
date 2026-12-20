namespace CppSpy.Core.Decompiler;

internal static class TypeArgInference
{
    public static bool Infers(int typeArgCount, IReadOnlyList<(int GenericNumber, bool ArgMatches)> parameters) =>
        Enumerable.Range(0, typeArgCount).All(number => parameters.Any(parameter => parameter.GenericNumber == number && parameter.ArgMatches));

    public static bool SameType(CsType left, CsType right) =>
        left.Kind == right.Kind && left.Name == right.Name && left.TypeDef == right.TypeDef;
}
