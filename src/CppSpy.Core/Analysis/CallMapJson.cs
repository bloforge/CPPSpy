using System.Text;
using System.Text.Json;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Analysis;

public static class CallMapJson
{
    public static string Build(BinaryImage image, CancellationToken cancellationToken = default)
    {
        var literals = LiteralSlots(image.Il2Cpp, cancellationToken);
        var functions = image.Functions.OrderBy(f => f.Addr).ToArray();
        var names = new Dictionary<ulong, (string Name, bool Managed)>();
        foreach (var function in functions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? managed = ManagedName(image.Il2Cpp, function);
            names.TryAdd(function.Addr, (managed ?? function.DisplayName, managed is not null));
        }
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("library", Path.GetFileName(image.Path));
            writer.WriteString("baseAddress", Hex(image.BaseAddr));
            writer.WriteStartArray("functions");
            foreach (var function in functions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                WriteFunction(writer, image, function, names, literals);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteFunction(Utf8JsonWriter writer, BinaryImage image, Function function, Dictionary<ulong, (string Name, bool Managed)> names, IReadOnlyDictionary<ulong, int> literals)
    {
        var (name, managed) = names[function.Addr];
        writer.WriteStartObject();
        writer.WriteString("address", Hex(function.Addr));
        writer.WriteString("rva", Hex(function.Addr - image.BaseAddr));
        writer.WriteString("name", name);
        writer.WriteBoolean("managed", managed);
        writer.WriteNumber("size", function.Size);
        WriteLinks(writer, "callees", image, names, CallGraphBuilder.Callees(image, function.Addr));
        WriteLinks(writer, "callers", image, names, CallGraphBuilder.Callers(image, function.Addr));
        WriteStrings(writer, image, function, literals);
        writer.WriteEndObject();
    }

    private static void WriteLinks(Utf8JsonWriter writer, string property, BinaryImage image, Dictionary<ulong, (string Name, bool Managed)> names, IEnumerable<ulong> addresses)
    {
        writer.WriteStartArray(property);
        foreach (ulong address in addresses.Order())
        {
            writer.WriteStartObject();
            writer.WriteString("address", Hex(address));
            writer.WriteString("name", names.TryGetValue(address, out var known) ? known.Name : image.Describe(address) ?? NativeNames.Unnamed(address));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WriteStrings(Utf8JsonWriter writer, BinaryImage image, Function function, IReadOnlyDictionary<ulong, int> literals)
    {
        var literalIndexes = new SortedSet<int>();
        var nativeStrings = new SortedDictionary<ulong, DetectedString>();
        if (!function.IsPlt)
        {
            foreach (var xRef in image.XRefs.FromRange(function.Addr, function.End))
            {
                if (xRef.Kind != XRefKind.Data) continue;
                if (literals.TryGetValue(xRef.Dst, out int literal)) literalIndexes.Add(literal);
                else if (image.StringAt(xRef.Dst) is { } detected) nativeStrings.TryAdd(detected.Addr, detected);
            }
        }

        writer.WriteStartArray("stringLiterals");
        foreach (int literal in literalIndexes)
        {
            writer.WriteStartObject();
            writer.WriteNumber("index", literal);
            writer.WriteString("value", image.Il2Cpp!.Meta.GetStringLiteral(literal));
            writer.WriteEndObject();
        }
        writer.WriteEndArray();

        writer.WriteStartArray("nativeStrings");
        foreach (var detected in nativeStrings.Values)
        {
            writer.WriteStartObject();
            writer.WriteString("address", Hex(detected.Addr));
            writer.WriteString("value", detected.Text);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static Dictionary<ulong, int> LiteralSlots(Il2CppProgram? program, CancellationToken cancellationToken)
    {
        var slots = new Dictionary<ulong, int>();
        if (program is null) return slots;
        int count = program.Meta.StringLiterals.Length;
        foreach (var (slot, kind, index) in program.UsageSlots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (kind == Il2CppProgram.UsageKind.StringLiteral && index >= 0 && index < count) slots.TryAdd(slot, index);
        }
        return slots;
    }

    private static string? ManagedName(Il2CppProgram? program, Function function)
    {
        if (program is null) return null;
        if (function.Il2CppMethod >= 0 && function.Il2CppMethod < program.Methods.Length) return program.MethodDisplay(program.Methods[function.Il2CppMethod]);
        if (function.Il2CppGeneric >= 0 && function.Il2CppGeneric < program.GenericMethods.Length) return program.GenericMethodDisplay(program.GenericMethods[function.Il2CppGeneric]);
        return null;
    }

    private static string Hex(ulong value) => $"0x{value:X}";
}
