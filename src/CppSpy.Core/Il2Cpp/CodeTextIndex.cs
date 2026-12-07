using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public sealed record CodeTextHit(int Method, int Line, string Text);

public sealed record CodeTextSearch(IReadOnlyList<CodeTextHit> Hits, int MethodsScanned, int MethodsFailed, bool Capped);

public static class CodeTextIndex
{
    public const int MaxHits = 1000;
    private const int BatchSize = 1024;

    public static CodeTextSearch Search(MethodDecompiler decompiler, string query, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(decompiler.Program.Image, "code search");
        var program = decompiler.Program;
        var own = decompiler.Separate();
        PrepareNames(program);
        using var writers = new ThreadLocal<CSharpWriter>(() => new CSharpWriter(program, new CSharpOptions { BodyWriter = (method, builder, csharp) => own.WriteBody(method, builder, csharp) }));
        var methods = program.Methods.Where(m => m.Address != 0).GroupBy(m => m.Address).Select(g => g.First().Index).ToList();
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        var hits = new List<CodeTextHit>();
        int scanned = 0, failed = 0;
        for (int start = 0; start < methods.Count && hits.Count < MaxHits; start += BatchSize)
        {
            int first = start;
            var found = new List<CodeTextHit>?[Math.Min(BatchSize, methods.Count - start)];
            Parallel.For(0, found.Length, options, i => found[i] = SearchMethod(own, writers.Value!, methods[first + i], query, cancellationToken));
            foreach (var list in found)
            {
                if (list is null) failed++;
                else hits.AddRange(list.Take(MaxHits - hits.Count));
            }
            own.Invalidate();
            scanned += found.Length;
            progress?.Report($"searching decompiled code: {scanned:N0} of {methods.Count:N0} methods");
        }
        return new CodeTextSearch(hits, scanned, failed, hits.Count >= MaxHits);
    }

    private static List<CodeTextHit>? SearchMethod(MethodDecompiler decompiler, CSharpWriter writer, int methodIndex, string query, CancellationToken cancellationToken)
    {
        decompiler.BeginDocument(TimeSpan.FromMinutes(1), maxBytes: 256 * 1024, cancellationToken);
        try
        {
            string text = writer.WriteMethod(methodIndex).Text;
            return CodeTextMatch.Lines(text, query).Select(match => new CodeTextHit(methodIndex, match.Line, match.Text)).ToList();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            return null;
        }
        finally { decompiler.EndDocument(); }
    }

    internal static void PrepareNames(Il2CppProgram program)
    {
        for (int typeDef = 0; typeDef < program.Types.Length; typeDef++) program.Names.Type(typeDef);
        for (int method = 0; method < program.Methods.Length; method++) program.Names.Method(method);
        for (int field = 0; field < program.Meta.Fields.Length; field++) program.Names.Field(field);
        program.Image.FunctionAt(0);
    }
}
