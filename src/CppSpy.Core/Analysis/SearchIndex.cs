namespace CppSpy.Core.Analysis;

public enum HitKind { Symbol, String, Instruction, Comment }

public sealed record SearchHit(HitKind Kind, ulong Addr, string Text);

public sealed class SearchIndex : IDisposable
{
    private const int ChunkSize = 1 << 14;

    private readonly object _gate = new();
    private List<SearchHit> _rows = new();

    public void Build(BinaryImage image)
    {
        var rows = new List<SearchHit>(image.Functions.Count + image.Strings.Count + image.Imports.Count);
        foreach (var function in image.Functions)
        {
            Insert(rows, HitKind.Symbol, function.Addr, function.DisplayName);
            if (function.UserName is not null || function.Demangled is not null) Insert(rows, HitKind.Symbol, function.Addr, function.Name);
            foreach (string alias in function.Aliases) Insert(rows, HitKind.Symbol, function.Addr, alias);
        }
        foreach (var import in image.Imports) Insert(rows, HitKind.Symbol, import.PltAddr, import.DisplayName);
        foreach (var detectedString in image.Strings) Insert(rows, HitKind.String, detectedString.Addr, detectedString.Text);
        foreach (var (address, text) in image.Comments) Insert(rows, HitKind.Comment, address, text);
        lock (_gate) _rows = rows;
    }

    public void Add(HitKind kind, ulong address, string text)
    {
        lock (_gate) Insert(_rows, kind, address, text);
    }

    public List<SearchHit> Search(string query, ISet<HitKind>? kinds = null, int limit = 500)
    {
        query = query.Trim();
        if (query.Length == 0 || limit <= 0) return new List<SearchHit>();
        bool every = kinds is not { Count: > 0 };

        lock (_gate)
        {
            var rows = _rows;
            int chunks = (rows.Count + ChunkSize - 1) / ChunkSize;
            var best = new List<(long Rank, int Row)>[chunks];
            Parallel.For(0, chunks, chunk =>
            {
                var found = new List<(long Rank, int Row)>();
                int end = Math.Min(rows.Count, (chunk + 1) * ChunkSize);
                for (int i = chunk * ChunkSize; i < end; i++)
                {
                    var row = rows[i];
                    if (!every && !kinds!.Contains(row.Kind)) continue;
                    int at = row.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                    if (at >= 0) found.Add((Rank(row.Text, query, at), i));
                }
                found.Sort();
                if (found.Count > limit) found.RemoveRange(limit, found.Count - limit);
                best[chunk] = found;
            });
            return best.SelectMany(found => found).OrderBy(hit => hit.Rank).ThenBy(hit => hit.Row).Take(limit).Select(hit => rows[hit.Row]).ToList();
        }
    }

    public void Dispose()
    {
        lock (_gate) _rows = new List<SearchHit>();
    }

    private static long Rank(string text, string query, int at)
    {
        long group = text.Length == query.Length ? 0 : at == 0 ? 1 : 2;
        return (group << 32) | (uint)text.Length;
    }

    private static void Insert(List<SearchHit> rows, HitKind kind, ulong address, string text)
    {
        if (text.Length > 0) rows.Add(new SearchHit(kind, address, text));
    }
}
