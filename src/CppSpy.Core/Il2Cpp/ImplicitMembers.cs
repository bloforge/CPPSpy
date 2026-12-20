namespace CppSpy.Core.Il2Cpp;

internal static class ImplicitMembers
{
    public static bool IsDefaultConstructorShape(int parameterCount, int access, bool abstractType, int instanceConstructors) =>
        parameterCount == 0 && instanceConstructors == 1 && (access == 6 || (access == 4 && abstractType));

    public static bool IsEmptyBody(string body) => body.Where(c => !char.IsWhiteSpace(c)).SequenceEqual("{}");
}
