namespace CppSpy.Core.Il2Cpp.IlRecovery;

public sealed class IlRecoveryReport
{
    private sealed record Row(string Method, string? StubReason);

    private readonly List<Row> _rows = new();

    public int Emitted { get; private set; }
    public int Stubbed { get; private set; }
    public Dictionary<string, int> StubReasons { get; } = new(StringComparer.Ordinal);

    internal void Add(string method, string? stubReason)
    {
        _rows.Add(new Row(method, stubReason));
        if (stubReason is null) { Emitted++; return; }
        Stubbed++;
        StubReasons[stubReason] = StubReasons.GetValueOrDefault(stubReason) + 1;
    }

    public void Write(string path)
    {
        using var writer = new StreamWriter(path, false, new System.Text.UTF8Encoding(false));
        writer.WriteLine($"emitted il: {Emitted}");
        writer.WriteLine($"stubbed: {Stubbed}");
        foreach (var (reason, count) in StubReasons.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal))
            writer.WriteLine($"  {count,8}  {reason}");
        writer.WriteLine();
        foreach (var row in _rows)
            writer.WriteLine(row.StubReason is null ? $"il    {row.Method}" : $"stub  {row.Method}  ({row.StubReason})");
    }
}
