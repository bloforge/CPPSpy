using System.Globalization;
using System.Text;
using System.Text.Json;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class MonoBehaviourReader
{
    private const int MinimumVersion = 29;
    private const uint SerializableFlag = 0x2000;
    private const ushort NonSerializedFlag = 0x80;
    private const ushort StaticFlag = 0x10;
    private const ushort InitOnlyFlag = 0x20;
    private const ushort LiteralFlag = 0x40;
    private const ushort PublicMask = 0x7;
    private const ushort PublicFlag = 0x6;

    private static readonly string[] UnityBaseClasses = ["MonoBehaviour", "ScriptableObject", "Object"];

    public static Result<AssetValue> Read(Il2CppProgram program, int typeDef, ReadOnlyMemory<byte> data, bool bigEndian)
    {
        if (program.Meta.Version < MinimumVersion)
            return Result<AssetValue>.Fail($"field attributes need metadata version {MinimumVersion} or later, this build is {program.Meta.Version}");
        if (typeDef < 0 || typeDef >= program.Types.Length) return Result<AssetValue>.Fail("type not found");
        var builder = new AssetTypeBuilder(program);
        if (builder.RootType(typeDef) is not { } type) return Result<AssetValue>.Fail("type has no serializable fields");
        var reader = new AssetLayoutReader(data, bigEndian);
        return Result<AssetValue>.Ok(reader.ReadObject(program.Types[typeDef].Name, type));
    }

    public static Result<int> FindTypeDef(Il2CppProgram program, string assembly, string namespaceName, string className)
    {
        var parts = className.Split('/', '+');
        for (int i = 0; i < program.Types.Length; i++)
        {
            var type = program.Types[i];
            if (type.DeclaringIndex >= 0 || type.ImageIndex < 0 || type.Name != parts[0] || type.Namespace != namespaceName) continue;
            if (!AssemblyMatches(program.Images[type.ImageIndex].Name, assembly)) continue;
            if (NestedByPath(program, i, parts) is { } nested) return Result<int>.Ok(nested);
        }
        return Result<int>.Fail("type not found");
    }

    private static int? NestedByPath(Il2CppProgram program, int typeIndex, string[] parts)
    {
        int current = typeIndex;
        for (int k = 1; k < parts.Length; k++)
        {
            int next = program.Types[current].Nested.FirstOrDefault(index => program.Types[index].Name == parts[k], -1);
            if (next < 0) return null;
            current = next;
        }
        return current;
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
        return Encoding.UTF8.GetString(stream.ToArray());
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
                double real = Convert.ToDouble(value.Value, CultureInfo.InvariantCulture);
                if (double.IsFinite(real)) writer.WriteNumberValue(real);
                else writer.WriteStringValue(real.ToString(CultureInfo.InvariantCulture));
                return;
            case AssetKind.U64:
                writer.WriteNumberValue((ulong)value.Value!);
                return;
            default:
                writer.WriteNumberValue(Convert.ToInt64(value.Value, CultureInfo.InvariantCulture));
                return;
        }
    }

    private sealed class AssetTypeBuilder
    {
        private readonly Il2CppProgram _p;
        private readonly CustomAttributeAnalyzer _attributes;
        private readonly Constants _constants;
        private readonly Dictionary<string, AssetType> _classes = new(StringComparer.Ordinal);

        public AssetTypeBuilder(Il2CppProgram program)
        {
            _p = program;
            _constants = new Constants(program);
            _attributes = new CustomAttributeAnalyzer(program, _constants);
        }

        public AssetType? RootType(int typeDef) => ClassType(typeDef, Array.Empty<TypeRef>(), depth: 0, root: true);

        private AssetType? ClassType(int typeDef, IReadOnlyList<TypeRef> args, int depth, bool root)
        {
            if (depth > AssetLayoutReader.MaxDepth) return null;
            string key = $"{typeDef}|{root}|{depth}|{string.Join(",", args.Select(Key))}";
            if (_classes.TryGetValue(key, out var cached)) return cached;

            var substitutions = Substitutions(typeDef, args);
            var fields = new List<AssetField>();
            foreach (var (owner, _, map) in Chain(typeDef, args, substitutions, root))
                AddOwnerFields(owner, map, depth, fields);

            var type = AssetType.Struct(_p.Types[typeDef].Name, fields.ToArray());
            _classes[key] = type;
            return type;
        }

        private void AddOwnerFields(int owner, IReadOnlyDictionary<int, TypeRef> map, int depth, List<AssetField> fields)
        {
            foreach (int field in _p.TypeFields(owner))
            {
                if (!IsSerializedField(field, owner)) continue;
                string name = _p.Meta.GetString(_p.Meta.Fields[field].NameIndex);
                var fieldType = Resolve(_p.TypeTable.Get(_p.Meta.Fields[field].TypeIndex), map);
                if (HasSerializeReference(field, owner))
                {
                    fields.Add(new AssetField(name, Unknown(fieldType)));
                    continue;
                }
                if (TypeOf(fieldType, depth + 1) is { } asset) fields.Add(new AssetField(name, asset));
            }
        }

        private List<(int Owner, TypeRef[] Args, Dictionary<int, TypeRef> Map)> Chain(int typeDef, IReadOnlyList<TypeRef> args, Dictionary<int, TypeRef> substitutions, bool root)
        {
            var chain = new List<(int, TypeRef[], Dictionary<int, TypeRef>)>();
            int current = typeDef;
            var currentArgs = args.ToArray();
            var map = substitutions;
            bool first = true;
            while (current >= 0 && !IsUnityBase(current) && !IsSystemAssembly(current))
            {
                if (first || root || IsSerializable(current)) chain.Add((current, currentArgs, map));
                first = false;
                int parentIndex = _p.Meta.Types[current].ParentIndex;
                if (parentIndex < 0) break;
                var parent = Resolve(_p.TypeTable.Get(parentIndex), map);
                current = parent.TypeDef;
                currentArgs = parent.Args;
                map = Substitutions(current, currentArgs);
            }
            chain.Reverse();
            return chain;
        }

        private Dictionary<int, TypeRef> Substitutions(int typeDef, IReadOnlyList<TypeRef> args)
        {
            var map = new Dictionary<int, TypeRef>();
            if (typeDef < 0) return map;
            int containerIndex = _p.Types[typeDef].Def.GenericContainerIndex;
            if (containerIndex < 0 || containerIndex >= _p.Meta.GenericContainers.Length) return map;
            var container = _p.Meta.GenericContainers[containerIndex];
            for (int j = 0; j < container.TypeArgc && j < args.Count; j++)
                map[container.GenericParameterStart + j] = args[j];
            return map;
        }

        private static TypeRef Resolve(TypeRef type, IReadOnlyDictionary<int, TypeRef> map)
        {
            if (type.Code is Et.Var or Et.MVar && map.TryGetValue(type.GenericParam, out var argument)) return argument;
            if (type.Args.Length == 0 && type.Element is null) return type;
            return new TypeRef
            {
                Code = type.Code,
                ByRef = type.ByRef,
                Pinned = type.Pinned,
                TypeDef = type.TypeDef,
                Element = type.Element is null ? null : Resolve(type.Element, map),
                Args = type.Args.Select(arg => Resolve(arg, map)).ToArray(),
                GenericParam = type.GenericParam,
                Rank = type.Rank,
            };
        }

        private AssetType? TypeOf(TypeRef type, int depth)
        {
            if (depth > AssetLayoutReader.MaxDepth) return Unknown(type);
            if (type.ByRef || type.Code is Et.Ptr or Et.FnPtr or Et.Object or Et.Void or Et.Array) return null;
            switch (type.Code)
            {
                case Et.Var or Et.MVar:
                    return Unknown(type);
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
                    return ListOf(type.Element, depth);
                case Et.GenericInst when IsGenericList(type) && type.Args.Length == 1:
                    return ListOf(type.Args[0], depth);
                case Et.GenericInst when type.TypeDef >= 0 && !IsSystemAssembly(type.TypeDef) && IsSerializable(type.TypeDef):
                    return ClassType(type.TypeDef, type.Args, depth, root: false);
                case Et.Class or Et.ValueType when type.TypeDef >= 0:
                    return NamedType(type, depth);
                default:
                    return null;
            }
        }

        private AssetType? ListOf(TypeRef element, int depth)
        {
            var elementType = TypeOf(element, depth + 1);
            if (elementType is null) return null;
            if (elementType.Kind is AssetKind.Array) return null;
            return AssetType.ArrayOf(elementType);
        }

        private AssetType? NamedType(TypeRef type, int depth)
        {
            var info = _p.Types[type.TypeDef];
            if (IsSystemAssembly(type.TypeDef)) return null;
            if (info.IsEnum) return EnumType(type.TypeDef, info.Name);
            if (info.IsInterface || IsDelegate(type.TypeDef)) return null;
            if (info.Namespace == "UnityEngine")
            {
                if (type.Code == Et.Class && DerivesFromUnityObject(type.TypeDef)) return new AssetType(AssetKind.PPtr, info.Name, AssetType.NoFields);
                if (UnityStructs.TryGetValue(info.Name, out var unity)) return unity;
                return Unknown(type);
            }
            if (!IsSerializable(type.TypeDef)) return null;
            return ClassType(type.TypeDef, type.Args, depth, root: false);
        }

        private AssetType? EnumType(int typeDef, string name)
        {
            return _constants.UnderlyingCode(typeDef) switch
            {
                Et.I1 => AssetType.Primitive(AssetKind.I8, name),
                Et.U1 => AssetType.Primitive(AssetKind.U8, name),
                Et.I2 => AssetType.Primitive(AssetKind.I16, name),
                Et.U2 => AssetType.Primitive(AssetKind.U16, name),
                Et.I4 => AssetType.Primitive(AssetKind.I32, name),
                Et.U4 => AssetType.Primitive(AssetKind.U32, name),
                _ => null,
            };
        }

        private AssetType Unknown(TypeRef type) => new(AssetKind.Unknown, type.Code is Et.Var or Et.MVar ? "unresolved generic parameter" : _p.TypeTable.Name(type), AssetType.NoFields);

        private bool IsSerializedField(int field, int owner)
        {
            ushort attrs = _p.FieldAttributes(field);
            if ((attrs & (StaticFlag | InitOnlyFlag | LiteralFlag | NonSerializedFlag)) != 0) return false;
            if ((attrs & PublicMask) == PublicFlag) return true;
            return _attributes.Describe(_p.Meta.Fields[field].Token, _p.Types[owner].ImageIndex).Any(line => line.Contains("SerializeField", StringComparison.Ordinal));
        }

        private bool HasSerializeReference(int field, int owner) =>
            _attributes.Describe(_p.Meta.Fields[field].Token, _p.Types[owner].ImageIndex).Any(line => line.Contains("SerializeReference", StringComparison.Ordinal));

        private bool IsSerializable(int typeDef) => (_p.Types[typeDef].Def.Flags & SerializableFlag) != 0;

        private bool IsGenericList(TypeRef type) =>
            _p.Types[type.TypeDef].Namespace == "System.Collections.Generic" && _p.Types[type.TypeDef].RawName == "List`1";

        private bool IsSystemAssembly(int typeDef)
        {
            int image = _p.Types[typeDef].ImageIndex;
            if (image < 0) return true;
            string name = _p.Images[image].Name;
            return SystemPrefixes.Any(prefix => name.Equals(prefix, StringComparison.OrdinalIgnoreCase) || name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase));
        }

        private static readonly string[] SystemPrefixes = ["mscorlib", "netstandard", "System"];

        private bool IsDelegate(int typeDef)
        {
            int parent = ParentOf(typeDef);
            return parent >= 0 && _p.Types[parent].Namespace == "System" && _p.Types[parent].Name is "MulticastDelegate" or "Delegate";
        }

        private bool IsUnityBase(int typeDef) =>
            _p.Types[typeDef].Namespace == "UnityEngine" && Array.IndexOf(UnityBaseClasses, _p.Types[typeDef].Name) >= 0;

        private bool DerivesFromUnityObject(int typeDef)
        {
            if (_p.Types[typeDef].Namespace == "UnityEngine" && _p.Types[typeDef].Name == "Object") return true;
            for (int current = ParentOf(typeDef); current >= 0; current = ParentOf(current))
                if (_p.Types[current].Namespace == "UnityEngine" && _p.Types[current].Name == "Object") return true;
            return false;
        }

        private int ParentOf(int typeDef)
        {
            int parentIndex = _p.Meta.Types[typeDef].ParentIndex;
            return parentIndex < 0 ? -1 : _p.TypeTable.Get(parentIndex).TypeDef;
        }

        private static string Key(TypeRef type) =>
            $"{type.Code}:{type.TypeDef}:{type.GenericParam}:{type.ByRef}[{string.Join(",", type.Args.Select(Key))}]({(type.Element is null ? "" : Key(type.Element))})";

        private static readonly Dictionary<string, AssetType> UnityStructs = new(StringComparer.Ordinal)
        {
            ["Vector2"] = AssetType.Floats("UnityEngine.Vector2", "x", "y"),
            ["Vector3"] = AssetType.Floats("UnityEngine.Vector3", "x", "y", "z"),
            ["Vector4"] = AssetType.Floats("UnityEngine.Vector4", "x", "y", "z", "w"),
            ["Quaternion"] = AssetType.Floats("UnityEngine.Quaternion", "x", "y", "z", "w"),
            ["Color"] = AssetType.Floats("UnityEngine.Color", "r", "g", "b", "a"),
            ["Rect"] = AssetType.Floats("UnityEngine.Rect", "x", "y", "width", "height"),
            ["Bounds"] = AssetType.Struct("UnityEngine.Bounds", new AssetField("m_Center", AssetType.Floats("UnityEngine.Vector3", "x", "y", "z")), new AssetField("m_Extent", AssetType.Floats("UnityEngine.Vector3", "x", "y", "z"))),
            ["Color32"] = AssetType.Struct("UnityEngine.Color32", new AssetField("r", AssetType.Primitive(AssetKind.U8, "byte")), new AssetField("g", AssetType.Primitive(AssetKind.U8, "byte")), new AssetField("b", AssetType.Primitive(AssetKind.U8, "byte")), new AssetField("a", AssetType.Primitive(AssetKind.U8, "byte"))),
            ["LayerMask"] = AssetType.Struct("UnityEngine.LayerMask", new AssetField("m_Bits", AssetType.Primitive(AssetKind.U32, "uint"))),
            ["Vector2Int"] = AssetType.Ints("UnityEngine.Vector2Int", "x", "y"),
            ["Vector3Int"] = AssetType.Ints("UnityEngine.Vector3Int", "x", "y", "z"),
            ["RectOffset"] = AssetType.Ints("UnityEngine.RectOffset", "m_Left", "m_Right", "m_Top", "m_Bottom"),
            ["BoundsInt"] = AssetType.Struct("UnityEngine.BoundsInt", new AssetField("m_Position", AssetType.Ints("UnityEngine.Vector3Int", "x", "y", "z")), new AssetField("m_Size", AssetType.Ints("UnityEngine.Vector3Int", "x", "y", "z"))),
        };
    }
}
