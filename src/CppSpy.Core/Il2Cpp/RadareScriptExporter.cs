using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class RadareScriptExporter
{
    public static string Build(BinaryImage image)
    {
        var program = image.Il2Cpp ?? throw new InvalidOperationException("no IL2CPP metadata is attached");
        var comments = program.UsageSlots()
            .Where(slot => slot.Kind == Il2CppProgram.UsageKind.StringLiteral)
            .Select(slot => (slot.Addr, program.Meta.GetStringLiteral(slot.Index)));
        return Lines(Il2CppExporter.NamedAddresses(image), comments);
    }

    internal static string Lines(IEnumerable<(ulong Addr, string Name, bool IsFunction)> names, IEnumerable<(ulong Addr, string Text)> comments)
    {
        var builder = new StringBuilder();
        foreach (var (addr, name, isFunction) in names)
        {
            if (isFunction) builder.Append("af+ 0x").Append(addr.ToString("x")).Append(' ').Append(name).Append('\n');
            else builder.Append("f ").Append(name).Append(" @ 0x").Append(addr.ToString("x")).Append('\n');
        }
        foreach (var (addr, text) in comments)
        {
            string safe = CommandText(text);
            if (safe.Length == 0) continue;
            builder.Append("CC ").Append(safe).Append(" @ 0x").Append(addr.ToString("x")).Append('\n');
        }
        return builder.ToString();
    }

    private static string CommandText(string text)
    {
        var builder = new StringBuilder();
        foreach (char character in text.Length > 200 ? text[..200] : text)
            builder.Append(char.IsAsciiLetterOrDigit(character) || character is ' ' or '_' or '.' or '-' or ',' or ':' or '/' or '(' or ')' or '[' or ']' or '<' or '>' or '=' or '+' or '\'' or '!' or '?' ? character : '_');
        return builder.ToString().Trim();
    }
}
