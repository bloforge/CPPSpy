using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Cli;

public static class FindRunner
{
    public static readonly IReadOnlyList<string> Kinds = ["type", "method", "field", "string"];

    public static async Task<int> RunAsync(FindOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        var pattern = NamePattern.Parse(options.Pattern);
        if (!pattern.IsOk)
        {
            error.WriteLine(pattern.Error);
            return 1;
        }
        using var workspace = await DumpRunner.OpenAsync(options.Input, options.Metadata, error, error, cancellationToken);
        if (workspace is null) return 1;
        if (workspace.Il2Cpp is not { } program)
        {
            error.WriteLine("no il2cpp metadata found; pass --metadata");
            return 1;
        }

        var lines = await Task.Run(() => Lines(program, pattern.Value!, options.Kind, cancellationToken), cancellationToken);
        foreach (string line in lines) output.WriteLine(line);
        if (lines.Count > 0) return 0;
        error.WriteLine($"no matches for {options.Pattern}");
        return 1;
    }

    public static IReadOnlyList<string> Lines(Il2CppProgram program, NamePattern pattern, string? kind = null, CancellationToken cancellationToken = default)
    {
        var lines = new List<string>();
        if (kind is null or "type") AddTypes(program, pattern, lines, cancellationToken);
        if (kind is null or "method") AddMethods(program, pattern, lines, cancellationToken);
        if (kind is null or "field") AddFields(program, pattern, lines, cancellationToken);
        if (kind is null or "string") AddStrings(program, pattern, lines, cancellationToken);
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static void AddTypes(Il2CppProgram program, NamePattern pattern, List<string> lines, CancellationToken cancellationToken)
    {
        for (int typeDef = 0; typeDef < program.Types.Length; typeDef++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fullName = program.TypeName(typeDef);
            if (pattern.IsMatch(pattern.Qualified ? fullName : program.Types[typeDef].Name)) lines.Add($"type\t{fullName}");
        }
    }

    private static void AddMethods(Il2CppProgram program, NamePattern pattern, List<string> lines, CancellationToken cancellationToken)
    {
        foreach (var method in program.Methods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (method.TypeIndex < 0 || method.TypeIndex >= program.Types.Length) continue;
            string typeName = program.TypeName(method.TypeIndex);
            if (!pattern.IsMatch(typeName, program.Names.Method(method.Index))) continue;
            string line = $"method\t{typeName}.{program.Index.MethodSignature(method, withReturn: false)}";
            lines.Add(method.Address == 0 ? line : $"{line}\t0x{method.Address - program.Image.BaseAddr:X}");
        }
    }

    private static void AddFields(Il2CppProgram program, NamePattern pattern, List<string> lines, CancellationToken cancellationToken)
    {
        for (int typeDef = 0; typeDef < program.Types.Length && typeDef < program.Meta.Types.Length; typeDef++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string typeName = program.TypeName(typeDef);
            int indexInType = 0;
            foreach (int fieldIndex in program.TypeFields(typeDef))
            {
                if (fieldIndex < 0 || fieldIndex >= program.Meta.Fields.Length) break;
                string name = program.FieldDisplayName(fieldIndex);
                if (pattern.IsMatch(typeName, name)) lines.Add(FieldLine(program, typeDef, fieldIndex, indexInType, $"field\t{typeName}.{name}"));
                indexInType++;
            }
        }
    }

    private static string FieldLine(Il2CppProgram program, int typeDef, int fieldIndex, int indexInType, string line)
    {
        if ((program.FieldAttributes(fieldIndex) & 0x50) != 0 || program.Meta.Types[typeDef].GenericContainerIndex >= 0) return line;
        int offset = program.FieldOffset(typeDef, indexInType);
        if (offset >= 0 && program.Types[typeDef].IsValueType) offset = Math.Max(0, offset - 0x10);
        return offset < 0 ? line : $"{line}\t0x{offset:X}";
    }

    private static void AddStrings(Il2CppProgram program, NamePattern pattern, List<string> lines, CancellationToken cancellationToken)
    {
        for (int index = 0; index < program.Meta.StringLiterals.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string text = program.Meta.GetStringLiteral(index);
            if (pattern.IsMatch(text)) lines.Add($"string\t\"{Constants.EscapeString(text)}\"");
        }
    }
}
