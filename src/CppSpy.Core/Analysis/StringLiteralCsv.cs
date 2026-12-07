using System.Globalization;
using System.Text;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Analysis;

public static class StringLiteralCsv
{
    public static string Build(Il2CppProgram program, UsageIndex usages, CancellationToken cancellationToken = default)
    {
        var image = program.Image;
        var builder = new StringBuilder();
        builder.Append(Row("index", "original text", "replaced text", "uses", "first use", "first use in")).Append("\r\n");
        int count = program.Meta.StringLiterals.Length;
        for (int index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string original = program.Meta.OriginalStringLiteral(index);
            string current = program.Meta.GetStringLiteral(index);
            var uses = usages.StringUses(index);
            var first = uses.Count > 0 ? uses[0] : null;
            string firstFunction = first is null ? "" : image.FunctionAt(first.Function)?.DisplayName ?? NativeNames.Unnamed(first.Function);
            builder.Append(Row(
                index.ToString(CultureInfo.InvariantCulture),
                original,
                current == original ? "" : current,
                uses.Count.ToString(CultureInfo.InvariantCulture),
                first is null ? "" : $"0x{first.Site:X}",
                firstFunction)).Append("\r\n");
        }
        return builder.ToString();
    }

    internal static string Row(params string[] fields) => string.Join(',', fields.Select(Field));

    internal static string Field(string text) =>
        text.AsSpan().IndexOfAny(",\"\r\n") < 0 ? text : $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
