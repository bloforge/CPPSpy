using System.Text.RegularExpressions;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Analysis;

public static class EndpointScanner
{
    private const string Tlds = "com|net|org|io|gg|co|dev|app|cloud|xyz|info|me|tv|cn|ru|jp|kr|de|uk|br|in";

    private static readonly Regex UrlPattern = new(@"\b(?:https?|wss?)://[^\s""'<>\\^`{|}]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Ipv4Pattern = new(
        @"(?<![\w.])(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?::\d{1,5})?(?![\w:]|\.\w)",
        RegexOptions.Compiled);

    private static readonly Regex HostPattern = new(
        @"(?<![\w.@/-])(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:" + Tlds + @")(?::\d{1,5})?(?![\w-]|\.\w)",
        RegexOptions.Compiled);

    private static readonly HashSet<string> ReversedRoots = new(Tlds.Split('|'), StringComparer.Ordinal);

    private static readonly string[] CloudSuffixes =
    {
        "firebaseio.com", "firebaseapp.com", "firebasestorage.app", "web.app", "googleapis.com", "cloudfunctions.net",
        "appspot.com", "run.app", "amazonaws.com", "cloudfront.net", "azurewebsites.net", "playfabapi.com",
    };

    public static List<(string Endpoint, string Kind)> Find(string text)
    {
        var found = new List<(string Endpoint, string Kind)>();
        if (text.Length < 4 || (!text.Contains('.') && !text.Contains("://", StringComparison.Ordinal))) return found;
        var rest = text.ToCharArray();
        foreach (Match match in UrlPattern.Matches(text))
        {
            string url = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']');
            int schemeEnd = url.IndexOf("://", StringComparison.Ordinal) + 3;
            if (url.Length <= schemeEnd) continue;
            found.Add((url, UrlKind(url, schemeEnd)));
            Array.Fill(rest, ' ', match.Index, match.Length);
        }
        string remaining = new(rest);
        foreach (Match match in Ipv4Pattern.Matches(remaining))
        {
            found.Add((match.Value, "ipv4"));
            Array.Fill(rest, ' ', match.Index, match.Length);
        }
        remaining = new string(rest);
        foreach (Match match in HostPattern.Matches(remaining))
        {
            string host = match.Value;
            if (ReversedRoots.Contains(host[..host.IndexOf('.')])) continue;
            found.Add((host, IsCloud(HostOnly(host)) ? "cloud host" : "host"));
        }
        return found;
    }

    public static List<EndpointHit> Scan(BinaryImage image, UsageIndex? usages, IReadOnlyList<AssetText>? assetTexts, CancellationToken cancellationToken)
    {
        var hits = new Dictionary<(string Endpoint, string Where), EndpointHit>();
        if (image.Il2Cpp is { } program)
        {
            int count = program.Meta.StringLiterals.Length;
            for (int index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var matches = Find(program.Meta.GetStringLiteral(index));
                if (matches.Count == 0) continue;
                var usedBy = UsedBy(image, usages, index);
                Add(hits, matches, $"string literal #{index}", usedBy);
            }
        }
        foreach (var detectedString in image.Strings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Add(hits, Find(detectedString.Text), $"native string at 0x{detectedString.Addr:X}", []);
        }
        foreach (var assetText in assetTexts ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            string field = assetText.Field.Length == 0 ? "" : $" {assetText.Field}";
            Add(hits, Find(assetText.Text), $"asset {assetText.File} #{assetText.PathId}{field}", []);
        }
        return hits.Values
            .OrderBy(hit => hit.Endpoint, StringComparer.Ordinal)
            .ThenBy(hit => hit.Where, StringComparer.Ordinal)
            .ToList();
    }

    private static void Add(Dictionary<(string Endpoint, string Where), EndpointHit> hits, List<(string Endpoint, string Kind)> matches, string where, IReadOnlyList<string> usedBy)
    {
        foreach (var (endpoint, kind) in matches)
            hits.TryAdd((endpoint, where), new EndpointHit(endpoint, kind, where, usedBy));
    }

    private static IReadOnlyList<string> UsedBy(BinaryImage image, UsageIndex? usages, int index)
    {
        if (usages is null) return [];
        var names = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var use in usages.StringUses(index))
            names.Add(image.FunctionAt(use.Function)?.DisplayName ?? NativeNames.Unnamed(use.Function));
        return names.ToList();
    }

    private static string UrlKind(string url, int schemeEnd)
    {
        if (url.StartsWith("ws", StringComparison.OrdinalIgnoreCase)) return "websocket";
        string authority = url[schemeEnd..];
        int end = authority.IndexOfAny(['/', '?', '#']);
        if (end >= 0) authority = authority[..end];
        int at = authority.LastIndexOf('@');
        if (at >= 0) authority = authority[(at + 1)..];
        return IsCloud(HostOnly(authority).ToLowerInvariant()) ? "cloud url" : "url";
    }

    private static string HostOnly(string authority)
    {
        int colon = authority.LastIndexOf(':');
        return colon >= 0 ? authority[..colon] : authority;
    }

    private static bool IsCloud(string host)
    {
        foreach (string suffix in CloudSuffixes)
            if (host == suffix || host.EndsWith("." + suffix, StringComparison.Ordinal)) return true;
        return false;
    }
}
