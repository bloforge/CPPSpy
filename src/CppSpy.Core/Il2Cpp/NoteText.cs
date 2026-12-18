namespace CppSpy.Core.Il2Cpp;

internal static class NoteText
{
    internal static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().ReplaceLineEndings("\n");
}
