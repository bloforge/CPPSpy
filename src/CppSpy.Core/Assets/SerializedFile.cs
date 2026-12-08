namespace CppSpy.Core.Assets;

public sealed record SerializedObject(long PathId, int ClassId, long Offset, long Size, int TypeIndex = -1);

public sealed record ScriptReference(int FileId, long PathId);

public sealed record MonoScriptInfo(string ClassName, string Namespace, string AssemblyName);

public sealed record MonoBehaviourInfo(MonoScriptInfo? Script, ScriptReference? ScriptRef, byte[] Payload);

public sealed class SerializedFile
{
    private const int MinimumVersion = 17;
    private const int MaximumVersion = 22;
    private const int MonoBehaviourClassId = 114;
    private const int MonoScriptClassId = 115;
    private const int TextAssetClassId = 49;
    private const int GameObjectClassId = 1;
    private const int ShaderClassId = 48;
    private static readonly HashSet<int> NamedClassIds = [21, 28, 43, 49, 74, 83, 89, 90, 115, 128, 213];
    private static readonly HashSet<int> ComponentClassIds =
    [
        4, 20, 23, 33, 50, 54, 58, 60, 61, 64, 65, 68, 70, 81, 82, 95, 96, 102, 108, 111, 120, 135, 136, 137, 143, 145, 195,
        198, 199, 208, 210, 212, 215, 218, 220, 222, 223, 224, 225,
    ];

    private readonly byte[] _data;
    private readonly Dictionary<long, SerializedObject> _byPathId;
    private readonly IReadOnlyList<TypeTree?> _typeTrees;

    private SerializedFile(uint version, bool bigEndian, string unityVersion, byte[] data, IReadOnlyList<SerializedObject> objects,
        IReadOnlyList<ScriptReference> scriptTypes, IReadOnlyList<string> externals, IReadOnlyList<TypeTree?> typeTrees)
    {
        Version = version;
        BigEndian = bigEndian;
        UnityVersion = unityVersion;
        _data = data;
        Objects = objects;
        ScriptTypes = scriptTypes;
        Externals = externals;
        _typeTrees = typeTrees;
        _byPathId = new Dictionary<long, SerializedObject>();
        foreach (var obj in objects) _byPathId.TryAdd(obj.PathId, obj);
    }

    private sealed record TypeRecord(int ClassId, TypeTree? Tree);

    public uint Version { get; }

    public bool BigEndian { get; }

    public string UnityVersion { get; }

    public IReadOnlyList<SerializedObject> Objects { get; }

    public IReadOnlyDictionary<long, SerializedObject> ObjectsByPathId => _byPathId;

    public IReadOnlyList<ScriptReference> ScriptTypes { get; }

    public IReadOnlyList<string> Externals { get; }

    internal long ObjectTableOffset { get; private init; }

    internal byte[] RawBytes => _data;

    public TypeTree? TypeTreeOf(SerializedObject obj) =>
        (uint)obj.TypeIndex < (uint)_typeTrees.Count ? _typeTrees[obj.TypeIndex] : null;

    public static byte[] JoinSplitParts(IReadOnlyList<byte[]> parts)
    {
        var joined = new byte[parts.Sum(p => (long)p.Length)];
        if (joined.Length > Array.MaxLength) throw new InvalidOperationException("split file is too large to load");
        int offset = 0;
        foreach (var part in parts)
        {
            part.CopyTo(joined, offset);
            offset += part.Length;
        }
        return joined;
    }

    public static Result<SerializedFile> Open(byte[] data)
    {
        try { return Result<SerializedFile>.Ok(Parse(data)); }
        catch (AssetFormatException exception)
        {
            return Result<SerializedFile>.Fail(exception.Message);
        }
    }

    public static string ClassName(int classId) => UnityAssetTables.ClassName(classId);

    public Result<byte[]> ObjectBytes(SerializedObject obj) =>
        Result<byte[]>.Ok(_data.AsSpan((int)obj.Offset, (int)obj.Size).ToArray());

    public Result<byte[]> TextAssetBytes(SerializedObject obj)
    {
        if (obj.ClassId != TextAssetClassId) return Result<byte[]>.Fail("object is not a TextAsset");
        try
        {
            var cursor = ObjectCursor(obj);
            cursor.ReadLengthPrefixedString();
            return Result<byte[]>.Ok(cursor.ReadBytes(cursor.ReadInt32()));
        }
        catch (AssetFormatException exception)
        {
            return Result<byte[]>.Fail(exception.Message);
        }
    }

    public Result<string> GameObjectName(SerializedObject obj)
    {
        if (obj.ClassId != GameObjectClassId) return Result<string>.Fail("object is not a GameObject");
        try
        {
            var cursor = ObjectCursor(obj);
            int components = cursor.ReadInt32();
            if (components < 0 || (long)components * 12 > cursor.Remaining) throw new AssetFormatException("component count is out of range");
            cursor.Skip((long)components * 12);
            cursor.ReadInt32();
            return Result<string>.Ok(cursor.ReadLengthPrefixedString());
        }
        catch (AssetFormatException exception)
        {
            return Result<string>.Fail(exception.Message);
        }
    }

    public Result<MonoBehaviourInfo> MonoBehaviour(SerializedObject obj)
    {
        if (obj.ClassId != MonoBehaviourClassId) return Result<MonoBehaviourInfo>.Fail("object is not a MonoBehaviour");
        try
        {
            var cursor = ObjectCursor(obj);
            cursor.Skip(12);
            cursor.ReadByte();
            cursor.Align4();
            int fileId = cursor.ReadInt32();
            var scriptRef = new ScriptReference(fileId, cursor.ReadInt64());
            cursor.ReadLengthPrefixedString();
            var payload = cursor.ReadBytes(cursor.Remaining);
            return Result<MonoBehaviourInfo>.Ok(new MonoBehaviourInfo(ResolveScript(scriptRef), scriptRef, payload));
        }
        catch (AssetFormatException exception)
        {
            return Result<MonoBehaviourInfo>.Fail(exception.Message);
        }
    }

    public ScriptReference? ScriptOf(SerializedObject obj)
    {
        if (obj.ClassId != MonoBehaviourClassId) return null;
        try
        {
            var cursor = ObjectCursor(obj);
            cursor.Skip(16);
            int fileId = cursor.ReadInt32();
            return new ScriptReference(fileId, cursor.ReadInt64());
        }
        catch (AssetFormatException)
        {
            return null;
        }
    }

    private string ComponentGameObjectName(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        long pathId = cursor.ReadInt64();
        return fileId == 0 && _byPathId.TryGetValue(pathId, out var target) && target.ClassId == GameObjectClassId
            ? GameObjectName(target).Value ?? string.Empty
            : string.Empty;
    }

    private string? TreeName(SerializedObject obj) =>
        (TypeTreeOf(obj) ?? (obj.ClassId == ShaderClassId ? NativeLayouts.TreeFor(obj.ClassId, UnityVersion) : null)) is { } tree ? TreeValueReader.ReadName(tree, ObjectCursor(obj)) : null;

    public MonoScriptInfo? MonoScriptAt(long pathId) => _byPathId.TryGetValue(pathId, out var target) ? MonoScript(target) : null;

    public Result<IReadOnlyList<string>> ComponentNames(SerializedObject obj)
    {
        if (obj.ClassId != GameObjectClassId) return Result<IReadOnlyList<string>>.Fail("object is not a GameObject");
        try
        {
            var cursor = ObjectCursor(obj);
            int count = CheckedCount(cursor, cursor.ReadInt32(), 12);
            var names = new List<string>(count);
            for (int i = 0; i < count; i++)
            {
                cursor.ReadInt32();
                long pathId = cursor.ReadInt64();
                names.Add(_byPathId.TryGetValue(pathId, out var component) ? ClassName(component.ClassId) : $"missing component {pathId}");
            }
            return Result<IReadOnlyList<string>>.Ok(names);
        }
        catch (AssetFormatException exception)
        {
            return Result<IReadOnlyList<string>>.Fail(exception.Message);
        }
    }

    public string ObjectName(SerializedObject obj)
    {
        try
        {
            if (obj.ClassId == GameObjectClassId) return GameObjectName(obj).Value ?? string.Empty;
            var cursor = ObjectCursor(obj);
            if (ComponentClassIds.Contains(obj.ClassId)) return ComponentGameObjectName(cursor);
            if (obj.ClassId == MonoBehaviourClassId)
            {
                cursor.Skip(12);
                cursor.ReadByte();
                cursor.Align4();
                cursor.Skip(12);
                return cursor.ReadLengthPrefixedString();
            }
            return NamedClassIds.Contains(obj.ClassId) ? cursor.ReadLengthPrefixedString() : TreeName(obj) ?? string.Empty;
        }
        catch (AssetFormatException)
        {
            return string.Empty;
        }
    }

    public MonoScriptInfo? MonoScript(SerializedObject obj)
    {
        if (obj.ClassId != MonoScriptClassId) return null;
        try
        {
            var cursor = ObjectCursor(obj);
            cursor.ReadLengthPrefixedString();
            cursor.ReadInt32();
            cursor.Skip(16);
            string className = cursor.ReadLengthPrefixedString();
            string nameSpace = cursor.ReadLengthPrefixedString();
            string assembly = cursor.ReadLengthPrefixedString();
            return new MonoScriptInfo(className, nameSpace, assembly);
        }
        catch (AssetFormatException)
        {
            return null;
        }
    }

    private MonoScriptInfo? ResolveScript(ScriptReference reference) => reference.FileId == 0 ? MonoScriptAt(reference.PathId) : null;

    private ByteCursor ObjectCursor(SerializedObject obj) =>
        new(_data, (int)obj.Offset, (int)(obj.Offset + obj.Size), BigEndian);

    private static SerializedFile Parse(byte[] data)
    {
        var header = new ByteCursor(data, 0, data.Length, true);
        long metadataSize = header.ReadUInt32();
        long fileSize = header.ReadUInt32();
        uint version = header.ReadUInt32();
        long dataOffset = header.ReadUInt32();
        bool bigEndian = header.ReadBool();
        header.Skip(3);
        if (version >= 22)
        {
            metadataSize = header.ReadUInt32();
            fileSize = header.ReadInt64();
            dataOffset = header.ReadInt64();
            header.Skip(8);
        }
        if (version < MinimumVersion || version > MaximumVersion)
            throw new AssetFormatException($"serialized file version {version} is not supported");
        if (fileSize > data.Length) throw new AssetFormatException("serialized file is truncated");
        long metadataEnd = header.Position + metadataSize;
        if (metadataEnd > fileSize || dataOffset > fileSize) throw new AssetFormatException("serialized file header points past the end of the file");

        var metadata = new ByteCursor(data, header.Position, (int)metadataEnd, bigEndian);
        string unityVersion = metadata.ReadNullTerminated();
        metadata.ReadUInt32();
        bool typeTreeEnabled = version >= 13 && metadata.ReadBool();

        var types = ReadTypes(metadata, version, typeTreeEnabled);
        long objectTableOffset = (metadata.Position + 4 + 3) & ~3L;
        var objects = ReadObjects(metadata, version, types, dataOffset, fileSize);
        var scriptTypes = ReadScriptTypes(metadata);
        var externals = ReadExternals(metadata, version);
        if (version >= 20) SkipTypes(metadata, version, typeTreeEnabled, isRef: true);
        if (version >= 5) metadata.ReadNullTerminated();

        return new SerializedFile(version, bigEndian, unityVersion, data, objects, scriptTypes, externals, types.Select(type => type.Tree).ToList()) { ObjectTableOffset = objectTableOffset };
    }

    private static List<TypeRecord> ReadTypes(ByteCursor cursor, uint version, bool typeTreeEnabled)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 4);
        var types = new List<TypeRecord>(count);
        for (int i = 0; i < count; i++) types.Add(ReadTypeRecord(cursor, version, typeTreeEnabled, isRef: false));
        return types;
    }

    private static void SkipTypes(ByteCursor cursor, uint version, bool typeTreeEnabled, bool isRef)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 4);
        for (int i = 0; i < count; i++) ReadTypeRecord(cursor, version, typeTreeEnabled, isRef);
    }

    private static TypeRecord ReadTypeRecord(ByteCursor cursor, uint version, bool typeTreeEnabled, bool isRef)
    {
        int classId = cursor.ReadInt32();
        if (version >= 16) cursor.ReadBool();
        ushort scriptTypeIndex = 0xFFFF;
        if (version >= 17) scriptTypeIndex = cursor.ReadUInt16();
        if ((version < 17 && classId < 0) || (version >= 17 && classId == MonoBehaviourClassId) || (isRef && scriptTypeIndex != 0xFFFF))
            cursor.Skip(16);
        cursor.Skip(16);
        var tree = typeTreeEnabled ? ReadTypeTree(cursor, version, isRef) : null;
        return new TypeRecord(classId, tree);
    }

    private static TypeTree ReadTypeTree(ByteCursor cursor, uint version, bool isRef)
    {
        var tree = TypeTreeReader.Read(cursor, version);
        if (version < 21) return tree;
        if (!isRef)
        {
            int dependencies = CheckedCount(cursor, cursor.ReadInt32(), 4);
            cursor.Skip((long)dependencies * 4);
            return tree;
        }
        cursor.ReadNullTerminated();
        cursor.ReadNullTerminated();
        cursor.ReadNullTerminated();
        return tree;
    }

    private static List<SerializedObject> ReadObjects(ByteCursor cursor, uint version, List<TypeRecord> types, long dataOffset, long fileSize)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 4);
        cursor.Align4();
        var objects = new List<SerializedObject>(count);
        for (int i = 0; i < count; i++)
        {
            cursor.Align4();
            long pathId = version >= 14 ? cursor.ReadInt64() : cursor.ReadUInt32();
            long byteOffset = version >= 22 ? cursor.ReadInt64() : cursor.ReadUInt32();
            long byteSize = cursor.ReadUInt32();
            int typeIdOrIndex = cursor.ReadInt32();
            if (version <= 15) cursor.ReadUInt16();
            if (version <= 16) cursor.ReadUInt16();
            if (version is >= 15 and <= 16) cursor.ReadByte();

            int typeIndex = ResolveTypeIndex(types, typeIdOrIndex);
            long absolute = dataOffset + byteOffset;
            if (byteOffset < 0 || absolute < 0 || absolute > fileSize || byteSize > fileSize - absolute)
                throw new AssetFormatException($"object {pathId} points past the end of the file");
            objects.Add(new SerializedObject(pathId, types[typeIndex].ClassId, absolute, byteSize, typeIndex));
        }
        return objects;
    }

    private static int ResolveTypeIndex(List<TypeRecord> types, int index)
    {
        if ((uint)index >= (uint)types.Count) throw new AssetFormatException("object type index is out of range");
        return index;
    }

    private static List<ScriptReference> ReadScriptTypes(ByteCursor cursor)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 12);
        var scripts = new List<ScriptReference>(count);
        for (int i = 0; i < count; i++)
        {
            int fileId = cursor.ReadInt32();
            cursor.Align4();
            scripts.Add(new ScriptReference(fileId, cursor.ReadInt64()));
        }
        return scripts;
    }

    private static List<string> ReadExternals(ByteCursor cursor, uint version)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 1);
        var externals = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            cursor.ReadNullTerminated();
            if (version >= 6)
            {
                cursor.Skip(16);
                cursor.ReadInt32();
            }
            externals.Add(cursor.ReadNullTerminated());
        }
        return externals;
    }

    private static int CheckedCount(ByteCursor cursor, int count, int minimumRecordSize)
    {
        if (count < 0 || (long)count * minimumRecordSize > cursor.Remaining) throw new AssetFormatException("record count is out of range");
        return count;
    }
}
