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
            builder.Append("f ").Append(isFunction ? "sym." : "").Append(FlagName(name)).Append(" @ 0x").Append(addr.ToString("x")).Append('\n');
        }
        foreach (var (addr, text) in comments)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Length > 200 ? text[..200] : text));
            builder.Append("CCu base64:").Append(encoded).Append(" @ 0x").Append(addr.ToString("x")).Append('\n');
        }
        return builder.ToString();
    }

    private static string FlagName(string name) => string.Concat(name.Select(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.' ? character : '_'));
}
