using System.Globalization;
using System.Text;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class ComplexityReport
{
    public static IReadOnlyList<ComplexityRow> Build(BinaryImage image, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(image, "complexity report");
        var functions = image.Functions.ToArray().Where(function => !function.IsPlt && function.Size > 0).OrderBy(function => function.Addr).ToArray();
        image.FunctionAt(0);
        var rows = new ComplexityRow?[functions.Length];
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.For(0, functions.Length, options, i =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows[i] = Measure(image, functions[i]);
        });
        return rows.OfType<ComplexityRow>().ToList();
    }

    public static string Csv(IEnumerable<ComplexityRow> rows)
    {
        var builder = new StringBuilder();
        builder.Append(StringLiteralCsv.Row("address", "name", "size", "instructions", "blocks", "complexity", "loops", "callers", "callees", "managed")).Append("\r\n");
        foreach (var row in rows)
            builder.Append(StringLiteralCsv.Row(
                $"0x{row.Addr:X}",
                row.Name,
                Number(row.Size),
                Number(row.Instructions),
                Number(row.Blocks),
                Number(row.Complexity),
                Number(row.Loops),
                Number(row.Callers),
                Number(row.Callees),
                row.Managed ? "yes" : "no")).Append("\r\n");
        return builder.ToString();
    }

    private static ComplexityRow? Measure(BinaryImage image, Function function)
    {
        var range = Arm64Disassembler.DisassembleRange(image, function.Addr, (int)Math.Min(function.Size, int.MaxValue));
        if (!range.IsOk) return null;
        var scratch = new Function { Addr = function.Addr, Size = function.Size, Name = function.Name };
        scratch.Instructions.AddRange(range.Value!);
        JumpTableResolver.Resolve(image, scratch);
        var blocks = BasicBlockBuilder.Build(scratch);

        var starts = new HashSet<ulong>(blocks.Select(block => block.Start));
        int edges = 0, loops = 0;
        foreach (var block in blocks)
            foreach (var edge in block.Edges.Where(edge => starts.Contains(edge.Target)))
            {
                edges++;
                if (edge.Target <= block.Start) loops++;
            }
        int complexity = blocks.Count == 0 ? 0 : Math.Max(1, edges - blocks.Count + 2);
        bool managed = function.Il2CppMethod >= 0 || function.Il2CppGeneric >= 0;
        return new ComplexityRow(function.Addr, function.DisplayName, function.Size, scratch.Instructions.Count, blocks.Count, complexity, loops, Callers(image, function), Callees(image, function), managed);
    }

    private static int Callers(BinaryImage image, Function function)
    {
        var callers = new HashSet<ulong>();
        foreach (var xRef in image.XRefs.To(function.Addr))
            if (xRef.Kind == XRefKind.Call) callers.Add(image.FunctionAt(xRef.Src)?.Addr ?? xRef.Src);
        return callers.Count;
    }

    private static int Callees(BinaryImage image, Function function)
    {
        var callees = new HashSet<ulong>();
        foreach (var xRef in image.XRefs.FromRange(function.Addr, function.End))
            if (xRef.Kind == XRefKind.Call) callees.Add(xRef.Dst);
        return callees.Count;
    }

    private static string Number(ulong value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
