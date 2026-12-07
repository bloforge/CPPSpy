using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public sealed record CodeTextHit(int Method, int Line, string Text);

public sealed record CodeTextSearch(IReadOnlyList<CodeTextHit> Hits, int MethodsScanned, int MethodsFailed, bool Capped);

public static class CodeTextIndex
{
    public const int MaxHits = 1000;
    private const int ReleaseEvery = 200;

    public static CodeTextSearch Search(MethodDecompiler decompiler, string query, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var program = decompiler.Program;
        var writer = new CSharpWriter(program, new CSharpOptions { BodyWriter = (method, builder, csharp) => decompiler.WriteBody(method, builder, csharp) });
        var methods = program.Methods.Where(m => m.Address != 0).GroupBy(m => m.Address).Select(g => g.First().Index).ToList();
        var hits = new List<CodeTextHit>();
        int scanned = 0, failed = 0;
        foreach (int methodIndex in methods)
        {
            if (hits.Count >= MaxHits) break;
            cancellationToken.ThrowIfCancellationRequested();
            if (scanned % ReleaseEvery == 0) decompiler.Invalidate();
            scanned++;
            try
            {
                string text = writer.WriteMethod(methodIndex).Text;
                foreach (var (line, lineText) in CodeTextMatch.Lines(text, query))
                {
                    if (hits.Count >= MaxHits) break;
                    hits.Add(new CodeTextHit(methodIndex, line, lineText));
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
            {
                failed++;
            }
            if (scanned % 500 == 0) progress?.Report($"searching decompiled code: {scanned:N0} of {methods.Count:N0} methods");
        }
        decompiler.Invalidate();
        return new CodeTextSearch(hits, scanned, failed, hits.Count >= MaxHits);
    }
}
