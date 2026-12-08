namespace CppSpy.Core.Il2Cpp;

internal static class CSharpIdentifier
{
    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal",
        "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float",
        "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new",
        "null", "object", "operator", "out", "override", "params", "private", "protected", "public", "readonly", "ref", "return",
        "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try",
        "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    public static string Escape(string name) => ReservedKeywords.Contains(name) ? "@" + name : name;

    public static string Qualified(string dotted, bool mustParse) => string.Join(".", dotted.Split('.').Select(part => Written(part, mustParse)));

    public static string Written(string name, bool mustParse)
    {
        if (!mustParse) return Escape(name);
        bool isExplicitInterfaceMember = name.Contains('.') && name[0] is not ('.' or '<');
        return isExplicitInterfaceMember ? name : Legal(name);
    }

    public static string Legal(string name)
    {
        if (name.Length == 0) return "_";
        var builder = new System.Text.StringBuilder(name.Length + 1);
        if (!IsIdentifierStart(name[0]) && IsIdentifierPart(name[0])) builder.Append('_');
        foreach (char character in name) builder.Append(IsIdentifierPart(character) ? character : '_');
        return Escape(builder.ToString());
    }

    private static bool IsIdentifierStart(char character) => char.IsLetter(character) || character == '_';

    private static bool IsIdentifierPart(char character) => char.IsLetterOrDigit(character) || character == '_';
}
