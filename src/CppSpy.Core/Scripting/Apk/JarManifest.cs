using System.Security.Cryptography;
using System.Text;

namespace CppSpy.Core.Scripting.Apk;

internal static class JarManifest
{
    private const string Break = "\r\n";

    public static string Header() => Folded("Manifest-Version: 1.0") + Folded("Created-By: CPPSpy") + Break;

    public static string Section(string name, byte[] digest) =>
        Folded("Name: " + name) + Folded("SHA-256-Digest: " + Convert.ToBase64String(digest)) + Break;

    public static string SignatureFile(byte[] manifest, IEnumerable<(string Name, string Section)> sections)
    {
        var builder = new StringBuilder();
        builder.Append(Folded("Signature-Version: 1.0"));
        builder.Append(Folded("Created-By: CPPSpy"));
        builder.Append(Folded("SHA-256-Digest-Manifest: " + Convert.ToBase64String(SHA256.HashData(manifest))));
        builder.Append(Break);
        foreach (var (name, section) in sections)
            builder.Append(Section(name, SHA256.HashData(Encoding.UTF8.GetBytes(section))));
        return builder.ToString();
    }

    public static Dictionary<string, string> Sections(string text)
    {
        var sections = new Dictionary<string, string>(StringComparer.Ordinal);
        int at = text.IndexOf(Break + Break, StringComparison.Ordinal);
        if (at < 0) return sections;
        at += 4;
        while (at < text.Length)
        {
            int end = text.IndexOf(Break + Break, at, StringComparison.Ordinal);
            if (end < 0) break;
            string section = text[at..(end + 4)];
            string? name = Attribute(section, "Name");
            if (name is not null) sections[name] = section;
            at = end + 4;
        }
        return sections;
    }

    public static string? Attribute(string section, string key)
    {
        string prefix = key + ": ";
        foreach (string line in section.Replace(Break + " ", "").Split(Break))
            if (line.StartsWith(prefix, StringComparison.Ordinal)) return line[prefix.Length..];
        return null;
    }

    private static string Folded(string text)
    {
        var builder = new StringBuilder();
        int at = 0;
        int width = 72;
        do
        {
            if (at > 0) builder.Append(' ');
            int take = Math.Min(width, text.Length - at);
            builder.Append(text, at, take).Append(Break);
            at += take;
            width = 71;
        } while (at < text.Length);
        return builder.ToString();
    }
}
