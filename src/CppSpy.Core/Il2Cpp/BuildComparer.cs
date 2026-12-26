namespace CppSpy.Core.Il2Cpp;

public sealed class BuildComparer
{
    private const int MaxText = 300;

    private readonly Il2CppProgram _old, _new;
    private readonly BuildMatch _match;
    private readonly Constants _oldConstants, _newConstants;
    private readonly BuildNames _oldNames, _newNames;
    private readonly Dictionary<int, int> _typeToNew, _methodToNew;
    private readonly List<BuildChange> _changes = new();

    private BuildComparer(Il2CppProgram oldProgram, Il2CppProgram newProgram, BuildMatch match)
    {
        (_old, _new, _match) = (oldProgram, newProgram, match);
        _oldConstants = new Constants(oldProgram);
        _newConstants = new Constants(newProgram);
        _typeToNew = match.Types.ToDictionary(pair => pair.Value, pair => pair.Key);
        _methodToNew = match.Methods.ToDictionary(method => method.OldMethod, method => method.NewMethod);
        _oldNames = new BuildNames(oldProgram,
            type => _typeToNew.TryGetValue(type, out int to) ? "t" + to : "old" + type,
            method => _methodToNew.TryGetValue(method, out int to) ? "m" + to : "old" + method);
        _newNames = new BuildNames(newProgram, type => "t" + type, method => "m" + method);
    }

    public static BuildComparison Compare(Il2CppProgram oldProgram, Il2CppProgram newProgram, BuildMatch match, CancellationToken cancellationToken = default)
    {
        var comparer = new BuildComparer(oldProgram, newProgram, match);
        comparer.AddTypes();
        comparer.AddFields(cancellationToken);
        int compared = comparer.AddMethods(cancellationToken);
        comparer.AddStrings();
        var ordered = comparer._changes
            .OrderBy(change => change.Member)
            .ThenBy(change => change.TypeName, StringComparer.Ordinal)
            .ThenBy(change => change.Name, StringComparer.Ordinal)
            .ToList();
        return new BuildComparison(ordered, match.Types.Count, compared);
    }

    private void AddTypes()
    {
        for (int type = 0; type < _new.Types.Length; type++)
            if (!_match.Types.ContainsKey(type)) _changes.Add(new BuildChange(BuildChangeKind.Added, BuildMemberKind.Type, _new.TypeName(type), _new.TypeName(type), "", -1, type, -1, type));
        for (int type = 0; type < _old.Types.Length; type++)
            if (!_typeToNew.ContainsKey(type)) _changes.Add(new BuildChange(BuildChangeKind.Removed, BuildMemberKind.Type, _old.TypeName(type), _old.TypeName(type), "", type, -1, type, -1));
    }

    private void AddFields(CancellationToken cancellationToken)
    {
        foreach (var (newType, oldType) in _match.Types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var olds = Fields(_old, oldType);
            var news = Fields(_new, newType);
            var common = news.Keys.Where(olds.ContainsKey).ToList();
            foreach (string name in common)
            {
                ComparePair(newType, oldType, olds[name], news[name]);
                olds.Remove(name);
                news.Remove(name);
            }
            if (common.Count == 0) PairRenamed(newType, oldType, olds, news);
            else if (OnlyRenamed(olds.Values, news.Values)) continue;
            foreach (int field in olds.Values) AddField(BuildChangeKind.Removed, newType, oldType, field, -1, _old.TypeTable.Name(FieldType(_old, field)));
            foreach (int field in news.Values) AddField(BuildChangeKind.Added, newType, oldType, -1, field, _new.TypeTable.Name(FieldType(_new, field)));
        }
    }

    private void ComparePair(int newType, int oldType, int oldField, int newField)
    {
        string detail = FieldDetail(oldType, newType, oldField, newField);
        if (detail.Length > 0) AddField(BuildChangeKind.Changed, newType, oldType, oldField, newField, detail);
    }

    private void PairRenamed(int newType, int oldType, Dictionary<string, int> olds, Dictionary<string, int> news)
    {
        var newLeft = news.OrderBy(pair => pair.Value).ToList();
        int at = 0;
        foreach (var (oldName, oldField) in olds.OrderBy(pair => pair.Value).ToList())
        {
            string key = _oldNames.Type(FieldType(_old, oldField));
            int found = newLeft.FindIndex(at, pair => _newNames.Type(FieldType(_new, pair.Value)) == key);
            if (found < 0) continue;
            ComparePair(newType, oldType, oldField, newLeft[found].Value);
            olds.Remove(oldName);
            news.Remove(newLeft[found].Key);
            at = found + 1;
        }
    }

    private bool OnlyRenamed(IEnumerable<int> olds, IEnumerable<int> news) =>
        olds.Order().Select(field => _oldNames.Type(FieldType(_old, field))).SequenceEqual(news.Order().Select(field => _newNames.Type(FieldType(_new, field))));

    private void AddField(BuildChangeKind kind, int newType, int oldType, int oldField, int newField, string detail)
    {
        string name = newField >= 0 ? _new.FieldDisplayName(newField) : _old.FieldDisplayName(oldField);
        _changes.Add(new BuildChange(kind, BuildMemberKind.Field, _new.TypeName(newType), name, Short(detail), oldField, newField, oldType, newType));
    }

    private string FieldDetail(int oldOwner, int newOwner, int oldField, int newField)
    {
        TypeRef oldType = FieldType(_old, oldField), newType = FieldType(_new, newField);
        string oldName = _old.TypeTable.Name(oldType), newName = _new.TypeTable.Name(newType);
        if (oldName != newName && _oldNames.Type(oldType) != _newNames.Type(newType)) return $"{oldName} -> {newName}";
        int oldOffset = _old.FieldOffset(oldOwner, oldField - _old.Meta.Types[oldOwner].FieldStart);
        int newOffset = _new.FieldOffset(newOwner, newField - _new.Meta.Types[newOwner].FieldStart);
        if (oldOffset >= 0 && newOffset >= 0 && oldOffset != newOffset) return $"offset 0x{oldOffset:X} -> 0x{newOffset:X}";
        string oldValue = DefaultValue(_old, _oldConstants, oldField, oldType), newValue = DefaultValue(_new, _newConstants, newField, newType);
        return oldValue == newValue ? "" : $"{oldValue} -> {newValue}";
    }

    private static string DefaultValue(Il2CppProgram program, Constants constants, int field, TypeRef type)
    {
        if (!constants.TryFieldDefault(field, out var value)) return "none";
        if (type.Code == Et.ValueType && type.TypeDef >= 0 && type.TypeDef < program.Types.Length && program.Types[type.TypeDef].IsEnum)
            type = new TypeRef { Code = constants.UnderlyingCode(type.TypeDef) };
        return constants.Format(type, constants.Read(type, value.DataIndex));
    }

    private static Dictionary<string, int> Fields(Il2CppProgram program, int type)
    {
        var fields = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (int field in program.TypeFields(type))
            if (field >= 0 && field < program.Meta.Fields.Length) fields.TryAdd(program.Meta.GetString(program.Meta.Fields[field].NameIndex), field);
        return fields;
    }

    private static TypeRef FieldType(Il2CppProgram program, int field) => program.TypeTable.Get(program.Meta.Fields[field].TypeIndex);

    private int AddMethods(CancellationToken cancellationToken)
    {
        var matchedNew = _methodToNew.Values.ToHashSet();
        foreach (var (newType, oldType) in _match.Types)
        {
            foreach (int method in _new.TypeMethods(newType))
                if (method >= 0 && method < _new.Methods.Length && !matchedNew.Contains(method)) AddMethod(BuildChangeKind.Added, -1, method, oldType, newType, "");
            foreach (int method in _old.TypeMethods(oldType))
                if (method >= 0 && method < _old.Methods.Length && !_methodToNew.ContainsKey(method)) AddMethod(BuildChangeKind.Removed, method, -1, oldType, newType, "");
        }

        if (!_old.Image.IsArm64 || !_new.Image.IsArm64) return 0;
        foreach (var program in new[] { _old, _new })
        {
            program.TryDecodeUsage(0, out _, out _);
            program.Image.FunctionAt(0);
        }
        var pairs = _match.Methods.Where(pair => _old.Methods[pair.OldMethod].Address != 0 && _new.Methods[pair.NewMethod].Address != 0).ToList();
        var differs = new bool[pairs.Count];
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        Parallel.For(0, pairs.Count, options, i => differs[i] = _oldNames.Fingerprint(pairs[i].OldMethod) != _newNames.Fingerprint(pairs[i].NewMethod));
        for (int i = 0; i < pairs.Count; i++)
        {
            if (!differs[i]) continue;
            var (oldMethod, newMethod) = (_old.Methods[pairs[i].OldMethod], _new.Methods[pairs[i].NewMethod]);
            AddMethod(BuildChangeKind.Changed, oldMethod.Index, newMethod.Index, oldMethod.TypeIndex, newMethod.TypeIndex, SizeDetail(oldMethod, newMethod));
        }
        return pairs.Count;
    }

    private string SizeDetail(MethodInfo oldMethod, MethodInfo newMethod)
    {
        ulong oldSize = _old.Image.FunctionAt(oldMethod.Address)?.Size ?? 0, newSize = _new.Image.FunctionAt(newMethod.Address)?.Size ?? 0;
        return oldSize == newSize ? $"{newSize:N0} bytes" : $"{oldSize:N0} -> {newSize:N0} bytes";
    }

    private void AddMethod(BuildChangeKind kind, int oldMethod, int newMethod, int oldType, int newType, string detail)
    {
        string name = newMethod >= 0 ? Signature(_new, newMethod) : Signature(_old, oldMethod);
        _changes.Add(new BuildChange(kind, BuildMemberKind.Method, _new.TypeName(newType), name, detail, oldMethod, newMethod, oldType, newType));
    }

    private static string Signature(Il2CppProgram program, int methodIndex)
    {
        var definition = program.Methods[methodIndex].Def;
        var parameters = Enumerable.Range(0, definition.ParameterCount)
            .Select(k => definition.ParameterStart + k)
            .Where(parameter => parameter >= 0 && parameter < program.Meta.Parameters.Length)
            .Select(parameter => program.TypeTable.Name(program.Meta.Parameters[parameter].TypeIndex));
        return $"{program.Names.Method(methodIndex)}({string.Join(", ", parameters)})";
    }

    private void AddStrings()
    {
        var olds = Literals(_old);
        var news = Literals(_new);
        foreach (var (text, index) in news)
            if (!olds.ContainsKey(text)) _changes.Add(new BuildChange(BuildChangeKind.Added, BuildMemberKind.String, "", Short(text), "", -1, index, -1, -1));
        foreach (var (text, index) in olds)
            if (!news.ContainsKey(text)) _changes.Add(new BuildChange(BuildChangeKind.Removed, BuildMemberKind.String, "", Short(text), "", index, -1, -1, -1));
    }

    private static Dictionary<string, int> Literals(Il2CppProgram program)
    {
        var literals = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < program.Meta.StringLiterals.Length; i++)
            if (program.Meta.OriginalStringLiteral(i) is { Length: > 0 } text) literals.TryAdd(text, i);
        return literals;
    }

    private static string Short(string text)
    {
        if (text.Length > MaxText) text = text[..MaxText] + "...";
        return text.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
    }
}
