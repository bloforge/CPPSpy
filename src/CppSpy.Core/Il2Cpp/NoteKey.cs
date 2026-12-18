namespace CppSpy.Core.Il2Cpp;

internal static class NoteKey
{
    internal static bool IsMethod(string key) => key.EndsWith(')') && key.Contains("::", StringComparison.Ordinal);

    internal static bool IsMember(string key) => !IsMethod(key) && key.Contains("::", StringComparison.Ordinal);
}
