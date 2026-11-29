using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CppSpy.Core.Analysis;

public static partial class JniDetector
{
    public static List<JniEntry> Detect(BinaryImage image)
    {
        var entries = new List<JniEntry>();
        var seen = new HashSet<ulong>();
        foreach (var symbol in image.Exports.Concat(image.DefinedSymbols))
        {
            if (symbol.Kind != SymbolKind.Function || symbol.Addr == 0 || !seen.Add(symbol.Addr)) continue;

            JniEntry? entry = symbol.Name switch
            {
                "JNI_OnLoad" => new JniEntry(symbol.Addr, symbol.Name, "JNI_OnLoad: library entry; native methods are usually registered here (RegisterNatives)", true),
                "JNI_OnUnload" => new JniEntry(symbol.Addr, symbol.Name, "JNI_OnUnload", false),
                var name when name.StartsWith("Java_", StringComparison.Ordinal) && DecodeJavaName(name) is { } decoded =>
                    new JniEntry(symbol.Addr, symbol.Name, decoded, false),
                _ => null,
            };
            if (entry is null) continue;
            entries.Add(entry);
            if (image.FunctionAt(entry.Addr) is { } function && function.Addr == entry.Addr) function.Note = "JNI: " + entry.Description;
        }
        entries.Sort((a, b) => a.Addr.CompareTo(b.Addr));
        return entries;
    }

    public static string? DecodeJavaName(string symbol)
    {
        if (!symbol.StartsWith("Java_", StringComparison.Ordinal) || symbol.Length <= 5) return null;
        string rest = symbol[5..];

        string? signature = null;
        for (int i = 0; i + 1 < rest.Length; i++)
        {
            if (rest[i] == '_' && rest[i + 1] == '_' && (i + 2 >= rest.Length || rest[i + 2] is not ('0' or '1' or '2' or '3')))
            {
                signature = rest[(i + 2)..];
                rest = rest[..i];
                break;
            }
        }

        string path = Unmangle(rest);
        int slash = path.LastIndexOf('/');
        if (slash <= 0 || slash == path.Length - 1) return null;
        string name = $"{path[..slash].Replace('/', '.')}.{path[(slash + 1)..]}";
        return signature is null ? name : $"{name}({Unmangle(signature).Replace('/', '.')})";
    }

    private static string Unmangle(string text)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char character = text[i];
            if (character != '_' || i + 1 >= text.Length)
            {
                builder.Append(character);
                continue;
            }

            char next = text[i + 1];
            if (next is '1' or '2' or '3')
            {
                builder.Append(next switch { '1' => '_', '2' => ';', _ => '[' });
                i++;
            }
            else if (next == '0' && i + 5 < text.Length && int.TryParse(text.AsSpan(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int codePoint))
            {
                builder.Append((char)codePoint);
                i += 5;
            }
            else
            {
                builder.Append('/');
            }
        }
        return builder.ToString();
    }

    [GeneratedRegex(@"^\((?:\[*(?:[BCDFIJSZ]|L[\w/$]+;))*\)\[*(?:[BCDFIJSZV]|L[\w/$]+;)$")]
    private static partial Regex SignaturePattern();

    public static List<DetectedString> SignatureStrings(BinaryImage image) =>
        image.Strings.Where(s => s.Text.Length >= 3 && SignaturePattern().IsMatch(s.Text)).ToList();
}
