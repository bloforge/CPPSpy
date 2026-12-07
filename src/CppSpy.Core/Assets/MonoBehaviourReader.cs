using System.Text.Json;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class MonoBehaviourReader
{
    private static readonly string[] UnityBaseClasses = ["MonoBehaviour", "ScriptableObject", "Object"];

    public static Result<AssetValue> Read(Il2CppProgram program, int typeDef, ReadOnlyMemory<byte> data, bool bigEndian)
    {
        if (typeDef < 0 || typeDef >= program.Types.Length) return Result<AssetValue>.Fail("type not found");
        var builder = new AssetTypeBuilder(program);
        if (builder.ClassType(typeDef, 0) is not { } type) return Result<AssetValue>.Fail("type has no serializable fields");
        var reader = new AssetLayoutReader(data, bigEndian);
        return Result<AssetValue>.Ok(reader.ReadObject(program.Types[typeDef].Name, type));
    }

    public static Result<int> FindTypeDef(Il2CppProgram program, string assembly, string namespaceName, string className)
    {
        for (int i = 0; i < program.Types.Length; i++)
        {
            var type = program.Types[i];
            if (type.DeclaringIndex >= 0 || type.Name != className || type.Namespace != namespaceName) continue;
            if (!AssemblyMatches(program.Images[type.ImageIndex].Name, assembly)) continue;
            return Result<int>.Ok(i);
        }
        return Result<int>.Fail("type not found");
    }

    private static bool AssemblyMatches(string imageName, string assembly)
    {
        if (imageName.Equals(assembly, StringComparison.OrdinalIgnoreCase)) return true;
        return imageName.Equals(assembly + ".dll", StringComparison.OrdinalIgnoreCase);
    }

    public static string WriteJson(AssetValue root)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("type", root.Type);
            writer.WritePropertyName("fields");
            WriteValue(writer, root);
            if (root.Notes is { Count: > 0 } notes)
            {
                writer.WritePropertyName("notes");
                writer.WriteStartArray();
                foreach (var note in notes) writer.WriteStringValue(note);
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteValue(Utf8JsonWriter writer, AssetValue value)
    {
        switch (value.Kind)
        {
            case AssetKind.Struct:
                writer.WriteStartObject();
                foreach (var child in value.Children ?? []) { writer.WritePropertyName(child.Name); WriteValue(writer, child); }
                writer.WriteEndObject();
                return;
            case AssetKind.Array:
                writer.WriteStartArray();
                foreach (var child in value.Children ?? []) WriteValue(writer, child);
                writer.WriteEndArray();
                return;
            case AssetKind.PPtr:
                var pptr = (Dictionary<string, object?>)value.Value!;
                writer.WriteStartObject();
                writer.WriteNumber("fileId", (int)pptr["fileId"]!);
                writer.WriteNumber("pathId", (long)pptr["pathId"]!);
                writer.WriteEndObject();
                return;
            case AssetKind.String:
                writer.WriteStringValue((string)value.Value!);
                return;
            case AssetKind.Bool:
                writer.WriteBooleanValue((bool)value.Value!);
                return;
            case AssetKind.F32:
            case AssetKind.F64:
                double real = Convert.ToDouble(value.Value, System.Globalization.CultureInfo.InvariantCulture);
                if (double.IsFinite(real)) writer.WriteNumberValue(real);
                else writer.WriteStringValue(real.ToString(System.Globalization.CultureInfo.InvariantCulture));
                return;
            case AssetKind.U64:
                writer.WriteNumberValue((ulong)value.Value!);
                return;
            default:
                writer.WriteNumberValue(Convert.ToInt64(value.Value, System.Globalization.CultureInfo.InvariantCulture));
                return;
        }
    }

    private sealed class AssetTypeBuilder
    {
        private readonly Il2CppProgram _p;
        private readonly CustomAttributeAnalyzer _attributes;

        public AssetTypeBuilder(Il2CppProgram program)
        {
            _p = program;
            _attributes = new CustomAttributeAnalyzer(program, new Constants(program));
        }

        public AssetType? ClassType(int typeDef, int depth)
        {
            if (depth > AssetLayoutReader.MaxDepth) return null;
            var fields = new List<AssetField>();
            foreach (int owner in Chain(typeDef))
                foreach (int field in _p.TypeFields(owner))
                    if (IsSerialized(field)) fields.Add(new AssetField(_p.Meta.GetString(_p.Meta.Fields[field].NameIndex), TypeOf(_p.Meta.Fields[field].TypeIndex, depth + 1)));
            return AssetType.Struct(_p.Types[typeDef].Name, fields.ToArray());
        }

        private List<int> Chain(int typeDef)
        {
            var chain = new List<int>();
            for (int current = typeDef; current >= 0 && !IsUnityBase(current); current = ParentOf(current))
                chain.Add(current);
            chain.Reverse();
            return chain;
        }

        private int ParentOf(int typeDef)
        {
            int parentIndex = _p.Meta.Types[typeDef].ParentIndex;
            return parentIndex < 0 ? -1 : _p.TypeTable.Get(parentIndex).TypeDef;
        }

        private bool IsUnityBase(int typeDef) =>
            _p.Types[typeDef].Namespace == "UnityEngine" && Array.IndexOf(UnityBaseClasses, _p.Types[typeDef].Name) >= 0;

        private bool IsSerialized(int field)
        {
            ushort attrs = _p.FieldAttributes(field);
            if ((attrs & 0x10) != 0 || (attrs & 0x20) != 0 || (attrs & 0x40) != 0) return false;
            var lines = _attributes.Describe(_p.Meta.Fields[field].Token);
            if (lines.Any(line => line.Contains("NonSerialized", StringComparison.Ordinal))) return false;
            return (attrs & 0x7) == 0x6 || lines.Any(line => line.Contains("SerializeField", StringComparison.Ordinal));
        }

        private AssetType TypeOf(int typeIndex, int depth) => TypeOf(_p.TypeTable.Get(typeIndex), depth);

        private AssetType TypeOf(TypeRef type, int depth)
        {
            if (depth > AssetLayoutReader.MaxDepth || type.ByRef) return UnknownNamed(_p.TypeTable.Name(type));
            switch (type.Code)
            {
                case Et.Boolean: return AssetType.Primitive(AssetKind.Bool, "bool");
                case Et.I1: return AssetType.Primitive(AssetKind.I8, "sbyte");
                case Et.U1: return AssetType.Primitive(AssetKind.U8, "byte");
                case Et.Char: return AssetType.Primitive(AssetKind.U16, "char");
                case Et.I2: return AssetType.Primitive(AssetKind.I16, "short");
                case Et.U2: return AssetType.Primitive(AssetKind.U16, "ushort");
                case Et.I4: return AssetType.Primitive(AssetKind.I32, "int");
                case Et.U4: return AssetType.Primitive(AssetKind.U32, "uint");
                case Et.I8: return AssetType.Primitive(AssetKind.I64, "long");
                case Et.U8: return AssetType.Primitive(AssetKind.U64, "ulong");
                case Et.R4: return AssetType.Primitive(AssetKind.F32, "float");
                case Et.R8: return AssetType.Primitive(AssetKind.F64, "double");
                case Et.String: return AssetType.Primitive(AssetKind.String, "string");
                case Et.SzArray when type.Element is not null:
                    return AssetType.ArrayOf(TypeOf(type.Element, depth + 1));
                case Et.GenericInst when IsGenericList(type) && type.Args.Length == 1:
                    return AssetType.ArrayOf(TypeOf(type.Args[0], depth + 1));
                case Et.Class or Et.ValueType or Et.GenericInst when type.TypeDef >= 0:
                    return NamedType(type, depth) ?? UnknownNamed(_p.TypeTable.Name(type));
                default:
                    return UnknownNamed(_p.TypeTable.Name(type));
            }
        }

        private bool IsGenericList(TypeRef type) =>
            _p.Types[type.TypeDef].Namespace == "System.Collections.Generic" && _p.Types[type.TypeDef].RawName == "List`1";

        private AssetType? NamedType(TypeRef type, int depth)
        {
            var info = _p.Types[type.TypeDef];
            if (info.IsEnum) return AssetType.Primitive(AssetKind.I32, info.Name);
            if (info.Namespace == "UnityEngine" && UnityStructs.TryGetValue(info.Name, out var unity)) return unity;
            if (type.Code == Et.Class && DerivesFromUnityObject(type.TypeDef)) return new AssetType(AssetKind.PPtr, info.Name, AssetType.NoFields);
            if (!IsSerializable(type.TypeDef)) return null;
            return ClassType(type.TypeDef, depth);
        }

        private bool DerivesFromUnityObject(int typeDef)
        {
            for (int current = ParentOf(typeDef); current >= 0; current = ParentOf(current))
                if (_p.Types[current].Namespace == "UnityEngine" && _p.Types[current].Name == "Object") return true;
            return false;
        }

        private bool IsSerializable(int typeDef) =>
            _attributes.Describe(_p.Meta.Types[typeDef].Token).Any(line => line.Contains("Serializable", StringComparison.Ordinal));

        private static AssetType UnknownNamed(string name) => new(AssetKind.Unknown, name, AssetType.NoFields);

        private static readonly Dictionary<string, AssetType> UnityStructs = new(StringComparer.Ordinal)
        {
            ["Vector2"] = AssetType.Floats("UnityEngine.Vector2", "x", "y"),
            ["Vector3"] = AssetType.Floats("UnityEngine.Vector3", "x", "y", "z"),
            ["Vector4"] = AssetType.Floats("UnityEngine.Vector4", "x", "y", "z", "w"),
            ["Quaternion"] = AssetType.Floats("UnityEngine.Quaternion", "x", "y", "z", "w"),
            ["Color"] = AssetType.Floats("UnityEngine.Color", "r", "g", "b", "a"),
            ["Rect"] = AssetType.Floats("UnityEngine.Rect", "x", "y", "width", "height"),
            ["Color32"] = AssetType.Struct("UnityEngine.Color32", new AssetField("r", AssetType.Primitive(AssetKind.U8, "byte")), new AssetField("g", AssetType.Primitive(AssetKind.U8, "byte")), new AssetField("b", AssetType.Primitive(AssetKind.U8, "byte")), new AssetField("a", AssetType.Primitive(AssetKind.U8, "byte"))),
            ["LayerMask"] = AssetType.Struct("UnityEngine.LayerMask", new AssetField("m_Bits", AssetType.Primitive(AssetKind.I32, "int"))),
            ["Bounds"] = AssetType.Struct("UnityEngine.Bounds", new AssetField("m_Center", AssetType.Floats("UnityEngine.Vector3", "x", "y", "z")), new AssetField("m_Extent", AssetType.Floats("UnityEngine.Vector3", "x", "y", "z"))),
            ["Matrix4x4"] = AssetType.Floats("UnityEngine.Matrix4x4", Enumerable.Range(0, 16).Select(i => "m" + i).ToArray()),
        };
    }
}
