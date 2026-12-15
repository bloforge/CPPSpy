using System.Text;

namespace CppSpy.Core.Analysis;

public static class EndpointReport
{
    public static string Markdown(IReadOnlyList<EndpointHit> hits)
    {
        var ordered = Order(hits);
        var builder = new StringBuilder();
        builder.AppendLine("# CPPSpy network endpoints");
        builder.AppendLine();
        if (ordered.Count == 0)
        {
            builder.AppendLine("no endpoints found");
            return builder.ToString();
        }
        int distinct = ordered.Select(hit => hit.Endpoint).Distinct(StringComparer.Ordinal).Count();
        builder.AppendLine($"{distinct} endpoint(s) in {ordered.Count} place(s)");
        builder.AppendLine();
        builder.AppendLine("| kind | endpoints |");
        builder.AppendLine("| --- | --- |");
        foreach (var group in ordered.GroupBy(hit => hit.Kind).OrderBy(group => group.Key, StringComparer.Ordinal))
            builder.AppendLine($"| {group.Key} | {group.Select(hit => hit.Endpoint).Distinct(StringComparer.Ordinal).Count()} |");
        builder.AppendLine();
        builder.AppendLine("| endpoint | kind | found in | used by |");
        builder.AppendLine("| --- | --- | --- | --- |");
        foreach (var hit in ordered)
            builder.AppendLine($"| {Cell(hit.Endpoint)} | {hit.Kind} | {Cell(hit.Where)} | {Cell(string.Join("; ", hit.UsedBy))} |");
        return builder.ToString();
    }

    public static string Csv(IReadOnlyList<EndpointHit> hits)
    {
        var builder = new StringBuilder();
        builder.Append(StringLiteralCsv.Row("endpoint", "kind", "found in", "used by")).Append("\r\n");
        foreach (var hit in Order(hits))
            builder.Append(StringLiteralCsv.Row(hit.Endpoint, hit.Kind, hit.Where, string.Join("; ", hit.UsedBy))).Append("\r\n");
        return builder.ToString();
    }

    internal static List<EndpointHit> Order(IReadOnlyList<EndpointHit> hits) => hits
        .OrderBy(hit => hit.Endpoint, StringComparer.Ordinal)
        .ThenBy(hit => hit.Where, StringComparer.Ordinal)
        .ToList();

    private static string Cell(string text) => SecretReport.Escape(text).Replace("|", "\\|", StringComparison.Ordinal);
}
