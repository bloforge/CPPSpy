using System.Text;
using CppSpy.Core.Explorer;

namespace CppSpy.Core.Analysis;

public static class SecretReport
{
    public static string Create(BinaryImage image, IReadOnlyList<SecretFinding> findings)
    {
        var rows = findings
            .OrderByDescending(finding => finding.Severity)
            .Select(finding => (finding.Severity, finding.Category, Where(finding.Tag), Text(image, finding.Tag)))
            .ToList();
        return Format(rows);
    }

    internal static string Format(IReadOnlyList<(SecretSeverity Severity, string Category, string Where, string Text)> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("CPPSpy secrets report");
        if (rows.Count == 0)
        {
            builder.AppendLine("no secrets found");
            return builder.ToString();
        }
        int high = rows.Count(row => row.Severity == SecretSeverity.High);
        builder.AppendLine($"{rows.Count} finding(s): {high} likely secret(s), {rows.Count - high} worth a look");
        builder.AppendLine();
        foreach (var (severity, category, where, text) in rows)
            builder.AppendLine($"[{(severity == SecretSeverity.High ? "likely secret" : "worth a look")}] {category} ({where}): {Escape(text)}");
        return builder.ToString();
    }

    internal static string Escape(string text) => text.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

    private static string Where(object tag) => tag switch
    {
        LiteralTag literalTag => $"managed string literal #{literalTag.Index}",
        DetectedString detectedString => $"binary string at 0x{detectedString.Addr:X}",
        _ => "unknown",
    };

    private static string Text(BinaryImage image, object tag) => tag switch
    {
        LiteralTag literalTag when image.Il2Cpp is { } program => program.Meta.GetStringLiteral(literalTag.Index),
        DetectedString detectedString => detectedString.Text,
        _ => "",
    };
}
