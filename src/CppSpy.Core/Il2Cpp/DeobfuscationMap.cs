using System.IO.Compression;

namespace CppSpy.Core.Il2Cpp;

public sealed record DeobfuscationStats(int TypesRenamed, int MembersRenamed, int UnknownTypes, int UnknownMembers, int SkippedLines);

public sealed class DeobfuscationMap
{
    private const int MaxNesting = 16;

    private readonly Il2CppProgram _p;
    private readonly Dictionary<string, int> _types = new(StringComparer.Ordinal);
    private int _numTypesRenamed;
    private int _numMembersRenamed;
    private int _numUnknownTypes;
    private int _numUnknownMembers;
    private int _numSkippedLines;

    private DeobfuscationMap(Il2CppProgram program)
    {
        _p = program;
        for (int typeDef = 0; typeDef < program.Types.Length; typeDef++) _types.TryAdd(FullName(typeDef), typeDef);
    }

    public static Result<DeobfuscationStats> Apply(Il2CppProgram program, byte[] data)
    {
        var text = ReadText(data);
        if (!text.IsOk) return Result<DeobfuscationStats>.Fail(text.Error!);
        var lines = text.Value!.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        if (lines.Count == 0) return Result<DeobfuscationStats>.Fail("deobfuscation map is empty");

        var map = new DeobfuscationMap(program);
        map.Deobfuscate(lines);
        if (map._numSkippedLines == lines.Count) return Result<DeobfuscationStats>.Fail("no obfuscated;deobfuscated lines in deobfuscation map");
        return Result<DeobfuscationStats>.Ok(new DeobfuscationStats(map._numTypesRenamed, map._numMembersRenamed, map._numUnknownTypes, map._numUnknownMembers, map._numSkippedLines));
    }

    private static Result<string> ReadText(byte[] data)
    {
        bool gzipped = data.Length > 2 && data[0] == 0x1F && data[1] == 0x8B;
        try
        {
            using Stream stream = gzipped ? new GZipStream(new MemoryStream(data), CompressionMode.Decompress) : new MemoryStream(data);
            using var reader = new StreamReader(stream);
            return Result<string>.Ok(reader.ReadToEnd());
        }
        catch (InvalidDataException)
        {
            return Result<string>.Fail("deobfuscation map is not valid gzip");
        }
    }

    private void Deobfuscate(List<string> lines)
    {
        foreach (var line in lines.Where(t => !t.Contains("::"))) ProcessLine(line);
        foreach (var line in lines.Where(t => t.Contains("::"))) ProcessLine(line);
    }

    private void ProcessLine(string line)
    {
        var split = line.Split(';');
        if (split.Length < 2 || split[0].Length == 0 || split[1].Length == 0 || split[1].EndsWith('.'))
        {
            _numSkippedLines++;
            return;
        }
        ProcessRemapping(split[0], split[1]);
    }

    private void ProcessRemapping(string obfuscated, string deobfuscated)
    {
        if (obfuscated.Contains("::"))
        {
            int index = obfuscated.IndexOf("::", StringComparison.Ordinal);
            int type = GetTypeByObfName(obfuscated[..index]);
            if (type < 0) return;
            int renamed = RenameMembers(type, obfuscated[(index + 2)..], deobfuscated);
            if (renamed == 0) _numUnknownMembers++;
            _numMembersRenamed += renamed;
            return;
        }

        int matchingType = GetTypeByObfName(obfuscated);
        if (matchingType < 0) return;
        _numTypesRenamed++;

        int lastDot = deobfuscated.LastIndexOf('.');
        if (_p.Types[matchingType].DeclaringIndex >= 0 || lastDot == -1)
        {
            _p.Names.TypeOverrides[matchingType] = deobfuscated;
            return;
        }

        string namespaceName = deobfuscated[..lastDot];
        _p.Names.NamespaceOverrides[matchingType] = namespaceName;
        SetNamespace(matchingType, namespaceName, 0);
        _p.Names.TypeOverrides[matchingType] = deobfuscated[(lastDot + 1)..];
    }

    private void SetNamespace(int typeDef, string namespaceName, int depth)
    {
        if (depth > MaxNesting) return;
        _p.Types[typeDef].Namespace = namespaceName;
        foreach (int nested in _p.Types[typeDef].Nested) SetNamespace(nested, namespaceName, depth + 1);
    }

    private int RenameMembers(int typeDef, string memberName, string deobfuscated)
    {
        var metadata = _p.Meta;
        var definition = metadata.Types[typeDef];
        int renamed = Rename(_p.Names.FieldOverrides, definition.FieldStart, definition.FieldCount, metadata.Fields.Length, index => metadata.GetString(metadata.Fields[index].NameIndex), memberName, deobfuscated);
        renamed += Rename(_p.Names.PropertyOverrides, definition.PropertyStart, definition.PropertyCount, metadata.Properties.Length, index => metadata.GetString(metadata.Properties[index].NameIndex), memberName, deobfuscated);
        renamed += Rename(_p.Names.EventOverrides, definition.EventStart, definition.EventCount, metadata.Events.Length, index => metadata.GetString(metadata.Events[index].NameIndex), memberName, deobfuscated);
        renamed += Rename(_p.Names.MethodOverrides, definition.MethodStart, definition.MethodCount, _p.Methods.Length, index => _p.Methods[index].Name, memberName, deobfuscated);
        return renamed;
    }

    private static int Rename(Dictionary<int, string> overrides, int start, int count, int length, Func<int, string> rawName, string memberName, string deobfuscated)
    {
        int renamed = 0;
        for (int k = 0; k < count; k++)
        {
            int index = start + k;
            if (index < 0 || index >= length || rawName(index) != memberName) continue;
            overrides[index] = deobfuscated;
            renamed++;
        }
        return renamed;
    }

    private int GetTypeByObfName(string obfuscated)
    {
        if (obfuscated.StartsWith('.')) obfuscated = obfuscated[1..];
        int lastDot = obfuscated.LastIndexOf('.');
        string withSlash = lastDot > 0 ? obfuscated[..lastDot] + "/" + obfuscated[(lastDot + 1)..] : obfuscated;
        if (_types.TryGetValue(obfuscated, out int typeDef) || _types.TryGetValue(withSlash, out typeDef)) return typeDef;
        _numUnknownTypes++;
        return -1;
    }

    private string FullName(int typeDef)
    {
        string name = _p.Types[typeDef].RawName;
        int outer = typeDef;
        for (int depth = 0; _p.Types[outer].DeclaringIndex >= 0 && depth < MaxNesting; depth++)
        {
            outer = _p.Types[outer].DeclaringIndex;
            name = _p.Types[outer].RawName + "/" + name;
        }
        string namespaceName = _p.Meta.GetString(_p.Meta.Types[outer].NamespaceIndex);
        return namespaceName.Length > 0 ? namespaceName + "." + name : name;
    }
}
