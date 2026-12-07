namespace CppSpy.Core.Assets;

public sealed record SerializedObject(long PathId, int ClassId, long Offset, long Size);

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
    private const uint TypeTreeMagic = 0x7474686d;
    private const int TypeTreeNodeSize = 24;
    private static readonly HashSet<int> NamedClassIds = [21, 28, 43, 49, 74, 83, 89, 90, 115, 128, 213];

    private readonly byte[] _data;
    private readonly Dictionary<long, SerializedObject> _byPathId;

    private SerializedFile(uint version, bool bigEndian, string unityVersion, byte[] data, IReadOnlyList<SerializedObject> objects,
        IReadOnlyList<ScriptReference> scriptTypes, IReadOnlyList<string> externals)
    {
        Version = version;
        BigEndian = bigEndian;
        UnityVersion = unityVersion;
        _data = data;
        Objects = objects;
        ScriptTypes = scriptTypes;
        Externals = externals;
        _byPathId = new Dictionary<long, SerializedObject>();
        foreach (var obj in objects) _byPathId.TryAdd(obj.PathId, obj);
    }

    public uint Version { get; }

    public bool BigEndian { get; }

    public string UnityVersion { get; }

    public IReadOnlyList<SerializedObject> Objects { get; }

    public IReadOnlyDictionary<long, SerializedObject> ObjectsByPathId => _byPathId;

    public IReadOnlyList<ScriptReference> ScriptTypes { get; }

    public IReadOnlyList<string> Externals { get; }

    internal long ObjectTableOffset { get; private init; }

    internal byte[] RawBytes => _data;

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
            if (obj.ClassId == MonoBehaviourClassId)
            {
                cursor.Skip(12);
                cursor.ReadByte();
                cursor.Align4();
                cursor.Skip(12);
                return cursor.ReadLengthPrefixedString();
            }
            return NamedClassIds.Contains(obj.ClassId) ? cursor.ReadLengthPrefixedString() : string.Empty;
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

        return new SerializedFile(version, bigEndian, unityVersion, data, objects, scriptTypes, externals) { ObjectTableOffset = objectTableOffset };
    }

    private static List<int> ReadTypes(ByteCursor cursor, uint version, bool typeTreeEnabled)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 4);
        var classIds = new List<int>(count);
        for (int i = 0; i < count; i++) classIds.Add(ReadTypeRecord(cursor, version, typeTreeEnabled, isRef: false));
        return classIds;
    }

    private static void SkipTypes(ByteCursor cursor, uint version, bool typeTreeEnabled, bool isRef)
    {
        int count = CheckedCount(cursor, cursor.ReadInt32(), 4);
        for (int i = 0; i < count; i++) ReadTypeRecord(cursor, version, typeTreeEnabled, isRef);
    }

    private static int ReadTypeRecord(ByteCursor cursor, uint version, bool typeTreeEnabled, bool isRef)
    {
        int classId = cursor.ReadInt32();
        if (version >= 16) cursor.ReadBool();
        ushort scriptTypeIndex = 0xFFFF;
        if (version >= 17) scriptTypeIndex = cursor.ReadUInt16();
        if ((version < 17 && classId < 0) || (version >= 17 && classId == MonoBehaviourClassId) || (isRef && scriptTypeIndex != 0xFFFF))
            cursor.Skip(16);
        cursor.Skip(16);
        if (typeTreeEnabled) SkipTypeTree(cursor, version, isRef);
        return classId;
    }

    private static void SkipTypeTree(ByteCursor cursor, uint version, bool isRef)
    {
        if (version >= 23)
        {
            cursor.Skip(16);
            if (cursor.ReadInt32() != 0) SkipTypeTreeBlob(cursor, version);
        }
        else
        {
            SkipTypeTreeBlob(cursor, version);
        }

        if (version < 21) return;
        if (!isRef)
        {
            int dependencies = CheckedCount(cursor, cursor.ReadInt32(), 4);
            cursor.Skip((long)dependencies * 4);
            return;
        }
        cursor.ReadNullTerminated();
        cursor.ReadNullTerminated();
        cursor.ReadNullTerminated();
    }

    private static void SkipTypeTreeBlob(ByteCursor cursor, uint version)
    {
        if (version >= 23)
        {
            if (cursor.ReadUInt32() != TypeTreeMagic) throw new AssetFormatException("type tree header is missing");
            cursor.ReadUInt32();
        }
        int nodeCount = cursor.ReadInt32();
        int stringBufferSize = cursor.ReadInt32();
        if (nodeCount < 0 || stringBufferSize < 0) throw new AssetFormatException("type tree size is out of range");
        int nodeSize = TypeTreeNodeSize + (version >= 18 ? 8 : 0);
        if ((long)nodeCount * nodeSize > cursor.Remaining) throw new AssetFormatException("type tree node count is out of range");
        cursor.Skip((long)nodeCount * nodeSize);
        cursor.Skip(stringBufferSize);
    }

    private static List<SerializedObject> ReadObjects(ByteCursor cursor, uint version, List<int> types, long dataOffset, long fileSize)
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

            int classId = version >= 16 ? ResolveType(types, typeIdOrIndex) : typeIdOrIndex;
            long absolute = dataOffset + byteOffset;
            if (byteOffset < 0 || absolute < 0 || absolute > fileSize || byteSize > fileSize - absolute)
                throw new AssetFormatException($"object {pathId} points past the end of the file");
            objects.Add(new SerializedObject(pathId, classId, absolute, byteSize));
        }
        return objects;
    }

    private static int ResolveType(List<int> types, int index)
    {
        if ((uint)index >= (uint)types.Count) throw new AssetFormatException("object type index is out of range");
        return types[index];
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
