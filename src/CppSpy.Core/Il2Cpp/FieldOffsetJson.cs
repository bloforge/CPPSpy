using System.Text;
using System.Text.Json;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public static class FieldOffsetJson
{
    public static string Build(Il2CppProgram program, Il2CppModel? model = null, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("metadataVersion", program.Meta.Version);
            writer.WriteStartArray("types");
            foreach (var image in program.Images)
            {
                for (int typeDef = image.FirstType; typeDef < image.FirstType + image.TypeCount && typeDef < program.Types.Length; typeDef++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (program.Types[typeDef].DeclaringIndex < 0) WriteType(writer, program, model, image.Name, typeDef);
                }
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteType(Utf8JsonWriter writer, Il2CppProgram program, Il2CppModel? model, string image, int typeDef)
    {
        var typeInfo = program.Types[typeDef];
        var definition = typeInfo.Def;
        writer.WriteStartObject();
        writer.WriteString("assembly", image);
        writer.WriteString("namespace", typeInfo.Namespace);
        writer.WriteString("name", program.Index.TypeFullName(typeDef));
        writer.WriteString("kind", Kind(program.Index.KindOf(typeDef)));
        if (definition.ParentIndex >= 0) writer.WriteString("baseType", program.TypeTable.Name(definition.ParentIndex, full: true));
        if (InstanceSize(program, model, typeDef) is { } size) writer.WriteNumber("instanceSize", size);
        writer.WriteStartArray("fields");
        int indexInType = 0;
        foreach (int fieldIndex in program.TypeFields(typeDef))
        {
            if (fieldIndex < 0 || fieldIndex >= program.Meta.Fields.Length) break;
            WriteField(writer, program, typeDef, fieldIndex, indexInType++);
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        foreach (int nested in typeInfo.Nested) WriteType(writer, program, model, image, nested);
    }

    private static void WriteField(Utf8JsonWriter writer, Il2CppProgram program, int typeDef, int fieldIndex, int indexInType)
    {
        ushort attrs = program.FieldAttributes(fieldIndex);
        bool isStatic = (attrs & 0x10) != 0, isLiteral = (attrs & 0x40) != 0;
        writer.WriteStartObject();
        writer.WriteString("name", program.FieldDisplayName(fieldIndex));
        writer.WriteString("type", program.TypeTable.Name(program.Meta.Fields[fieldIndex].TypeIndex, full: true));
        if (!isLiteral && program.Meta.Types[typeDef].GenericContainerIndex < 0)
        {
            int offset = program.FieldOffset(typeDef, indexInType);
            if (offset >= 0 && !isStatic && program.Types[typeDef].IsValueType) offset = Math.Max(0, offset - 0x10);
            if (offset >= 0) writer.WriteNumber("offset", offset);
        }
        writer.WriteBoolean("static", isStatic);
        writer.WriteBoolean("const", isLiteral);
        writer.WriteEndObject();
    }

    private static int? InstanceSize(Il2CppProgram program, Il2CppModel? model, int typeDef)
    {
        var typeInfo = program.Types[typeDef];
        if (model is null || typeInfo.Def.GenericContainerIndex >= 0 || typeInfo.IsInterface) return null;
        try
        {
            var layout = model.Layout(typeDef);
            return layout.SizeKnown ? layout.Size : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException or NullReferenceException)
        {
            return null;
        }
    }

    private static string Kind(TypeKind kind) => kind switch
    {
        TypeKind.Struct => "struct",
        TypeKind.Enum => "enum",
        TypeKind.Interface => "interface",
        TypeKind.Delegate => "delegate",
        _ => "class",
    };
}
