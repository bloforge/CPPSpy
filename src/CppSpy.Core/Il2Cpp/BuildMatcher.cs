using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class BuildMatcher
{
    private const int Rounds = 4;

    public static BuildMatch Match(Il2CppProgram oldProgram, Il2CppProgram newProgram, CancellationToken cancellationToken = default)
    {
        var state = new State(oldProgram, newProgram);
        state.MatchTypes(cancellationToken);
        state.MatchMethods(cancellationToken);
        return new BuildMatch(state.Types, state.TypeHow, state.Methods, newProgram.Types.Length, newProgram.Methods.Length);
    }

    public static string ToDeobfuscationMap(BuildMatch match, Il2CppProgram oldProgram, Il2CppProgram newProgram)
    {
        var builder = new StringBuilder();
        foreach (var (newType, oldType) in match.Types.OrderBy(pair => pair.Key))
        {
            string obfuscated = RawFullName(newProgram, newType);
            string clean = newProgram.Types[newType].DeclaringIndex >= 0 ? oldProgram.Names.Type(oldType) : CleanFullName(oldProgram, oldType);
            if (clean != obfuscated && clean.Length > 0) builder.Append(obfuscated).Append(';').Append(clean).Append('\n');
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var method in match.Methods)
        {
            var newMethod = newProgram.Methods[method.NewMethod];
            string raw = newMethod.Name, clean = oldProgram.Names.Method(method.OldMethod);
            if (raw == clean || raw.StartsWith('.') || clean.Length == 0) continue;
            string line = RawFullName(newProgram, newMethod.TypeIndex) + "::" + raw + ";" + clean;
            if (seen.Add(line)) builder.Append(line).Append('\n');
        }

        foreach (var (newType, oldType) in match.Types)
        {
            var newFields = Fields(newProgram, newType);
            var oldFields = Fields(oldProgram, oldType);
            if (newFields.Count != oldFields.Count) continue;
            for (int i = 0; i < newFields.Count; i++)
            {
                if (TypeOf(newProgram, newFields[i]) != TypeOf(oldProgram, oldFields[i])) break;
                string raw = newProgram.Meta.GetString(newProgram.Meta.Fields[newFields[i]].NameIndex), clean = oldProgram.FieldDisplayName(oldFields[i]);
                if (raw != clean) builder.Append(RawFullName(newProgram, newType)).Append("::").Append(raw).Append(';').Append(clean).Append('\n');
            }
        }
        return builder.ToString();
    }

    private static List<int> Fields(Il2CppProgram program, int typeDef) => program.TypeFields(typeDef).Where(f => f >= 0 && f < program.Meta.Fields.Length).ToList();

    private static byte TypeOf(Il2CppProgram program, int field)
    {
        int typeIndex = program.Meta.Fields[field].TypeIndex;
        return typeIndex >= 0 && typeIndex < program.TypeTable.Count ? program.TypeTable.Get(typeIndex).Code : (byte)0;
    }

    public static string RawFullName(Il2CppProgram program, int typeDef)
    {
        string name = program.Types[typeDef].RawName;
        int outer = typeDef;
        for (int depth = 0; program.Types[outer].DeclaringIndex >= 0 && depth < 16; depth++)
        {
            outer = program.Types[outer].DeclaringIndex;
            name = program.Types[outer].RawName + "/" + name;
        }
        string namespaceName = program.Meta.GetString(program.Meta.Types[outer].NamespaceIndex);
        return namespaceName.Length > 0 ? namespaceName + "." + name : name;
    }

    private static string CleanFullName(Il2CppProgram program, int typeDef)
    {
        string namespaceName = program.Types[typeDef].Namespace;
        string name = program.Names.Type(typeDef);
        return namespaceName.Length > 0 ? namespaceName + "." + name : name;
    }

    private sealed class State
    {
        private readonly Il2CppProgram _old, _new;
        private readonly Dictionary<int, int> _oldToNew = new();
        private readonly Dictionary<int, int> _methodOldToNew = new();
        private readonly HashSet<int> _takenNew = new();
        private readonly Dictionary<ulong, string> _oldStrings, _newStrings;

        public Dictionary<int, int> Types { get; } = new();
        public Dictionary<int, string> TypeHow { get; } = new();
        public List<MethodMatch> Methods { get; } = new();

        public State(Il2CppProgram oldProgram, Il2CppProgram newProgram)
        {
            _old = oldProgram;
            _new = newProgram;
            _oldStrings = StringsByFunction(oldProgram);
            _newStrings = StringsByFunction(newProgram);
        }

        public void MatchTypes(CancellationToken cancellationToken)
        {
            Unique(UnmatchedOld(), UnmatchedNew(), t => Kind(_old, t) + RawFullName(_old, t), t => Kind(_new, t) + RawFullName(_new, t), "name");
            for (int round = 0; round < Rounds; round++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int before = Types.Count;
                Unique(UnmatchedOld(), UnmatchedNew(), t => Shape(_old, t, true, false), t => Shape(_new, t, true, true), "shape");
                Unique(UnmatchedOld(), UnmatchedNew(), t => Shape(_old, t, false, false), t => Shape(_new, t, false, true), "fields");
                if (Types.Count == before) break;
            }
        }

        public void MatchMethods(CancellationToken cancellationToken)
        {
            foreach (var (newType, oldType) in Types)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var olds = _old.TypeMethods(oldType).Where(m => m >= 0 && m < _old.Methods.Length).ToList();
                var news = _new.TypeMethods(newType).Where(m => m >= 0 && m < _new.Methods.Length).ToList();
                MatchMethodsBy(olds, news, m => _old.Methods[m].Name + Signature(_old, m, false), m => _new.Methods[m].Name + Signature(_new, m, true), "name");
                MatchMethodsBy(olds, news, m => Signature(_old, m, false) + Strings(_old, _oldStrings, m), m => Signature(_new, m, true) + Strings(_new, _newStrings, m), "signature");
                var oldLeft = olds.Where(m => !_methodOldToNew.ContainsKey(m)).ToList();
                var newLeft = news.Where(m => !_takenNew.Contains(m)).ToList();
                if (oldLeft.Count == newLeft.Count)
                    for (int i = 0; i < oldLeft.Count; i++)
                        if (Signature(_old, oldLeft[i], false) == Signature(_new, newLeft[i], true)) Accept(oldLeft[i], newLeft[i], "order");
            }
        }

        private void MatchMethodsBy(List<int> olds, List<int> news, Func<int, string> oldKey, Func<int, string> newKey, string how)
        {
            var oldGroups = olds.Where(m => !_methodOldToNew.ContainsKey(m)).GroupBy(oldKey).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            foreach (var group in news.Where(m => !_takenNew.Contains(m)).GroupBy(newKey).Where(g => g.Count() == 1))
                if (oldGroups.TryGetValue(group.Key, out int oldMethod)) Accept(oldMethod, group.First(), how);
        }

        private void Accept(int oldMethod, int newMethod, string how)
        {
            if (_takenNew.Contains(newMethod) || !_methodOldToNew.TryAdd(oldMethod, newMethod)) return;
            _takenNew.Add(newMethod);
            Methods.Add(new MethodMatch(oldMethod, newMethod, how));
        }

        private IEnumerable<int> UnmatchedOld() => Enumerable.Range(0, _old.Types.Length).Where(t => !_oldToNew.ContainsKey(t));

        private IEnumerable<int> UnmatchedNew() => Enumerable.Range(0, _new.Types.Length).Where(t => !Types.ContainsKey(t));

        private void Unique(IEnumerable<int> olds, IEnumerable<int> news, Func<int, string?> oldKey, Func<int, string?> newKey, string how)
        {
            var oldGroups = olds.Select(t => (Type: t, Key: oldKey(t))).Where(x => x.Key is not null)
                .GroupBy(x => x.Key!, StringComparer.Ordinal).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Type, StringComparer.Ordinal);
            var newGroups = news.Select(t => (Type: t, Key: newKey(t))).Where(x => x.Key is not null)
                .GroupBy(x => x.Key!, StringComparer.Ordinal).Where(g => g.Count() == 1);
            foreach (var group in newGroups)
            {
                if (!oldGroups.TryGetValue(group.Key, out int oldType)) continue;
                int newType = group.First().Type;
                Types[newType] = oldType;
                _oldToNew[oldType] = newType;
                TypeHow[newType] = how;
            }
        }

        private static string Kind(Il2CppProgram program, int typeDef)
        {
            var info = program.Types[typeDef];
            return (info.IsInterface ? "I" : info.IsEnum ? "E" : info.IsValueType ? "V" : "C") + info.Arity + ":";
        }

        private string? Shape(Il2CppProgram program, int typeDef, bool withMethods, bool isNew)
        {
            var info = program.Types[typeDef];
            var definition = info.Def;
            if (definition.FieldCount == 0 && definition.MethodCount < 2) return null;
            var builder = new StringBuilder(Kind(program, typeDef));
            builder.Append(program.Meta.GetString(definition.NamespaceIndex)).Append('|');
            builder.Append(info.DeclaringIndex >= 0 ? TypeKey(info.DeclaringIndex, isNew) : "-").Append('|');
            builder.Append(definition.ParentIndex >= 0 && definition.ParentIndex < program.TypeTable.Count ? RefKey(program, program.TypeTable.Get(definition.ParentIndex), isNew) : "-").Append('|');
            foreach (int field in program.TypeFields(typeDef))
            {
                if (field < 0 || field >= program.Meta.Fields.Length) continue;
                int typeIndex = program.Meta.Fields[field].TypeIndex;
                builder.Append(typeIndex >= 0 && typeIndex < program.TypeTable.Count ? RefKey(program, program.TypeTable.Get(typeIndex), isNew) : "?").Append(',');
            }
            if (withMethods)
            {
                builder.Append('|').Append(definition.MethodCount).Append('|').Append(definition.NestedTypeCount).Append('|').Append(definition.InterfacesCount);
                foreach (int method in program.TypeMethods(typeDef))
                    if (method >= 0 && method < program.Methods.Length) builder.Append(';').Append(Signature(program, method, isNew));
            }
            return builder.ToString();
        }

        private string Signature(Il2CppProgram program, int methodIndex, bool isNew)
        {
            var method = program.Methods[methodIndex];
            var builder = new StringBuilder(method.IsStatic ? "s" : "i");
            if (method.IsVirtual) builder.Append('v');
            builder.Append('(');
            for (int k = 0; k < method.Def.ParameterCount; k++)
            {
                int parameter = method.Def.ParameterStart + k;
                if (parameter < 0 || parameter >= program.Meta.Parameters.Length) break;
                int typeIndex = program.Meta.Parameters[parameter].TypeIndex;
                builder.Append(typeIndex >= 0 && typeIndex < program.TypeTable.Count ? RefKey(program, program.TypeTable.Get(typeIndex), isNew) : "?").Append(',');
            }
            builder.Append(')');
            int returnType = method.Def.ReturnType;
            builder.Append(returnType >= 0 && returnType < program.TypeTable.Count ? RefKey(program, program.TypeTable.Get(returnType), isNew) : "?");
            return builder.ToString();
        }

        private string RefKey(Il2CppProgram program, TypeRef type, bool isNew)
        {
            var builder = new StringBuilder();
            builder.Append(type.Code);
            if (type.ByRef) builder.Append('&');
            if (type.Element is { } element) builder.Append('[').Append(RefKey(program, element, isNew)).Append(']');
            if (type.TypeDef >= 0) builder.Append(':').Append(TypeKey(type.TypeDef, isNew));
            if (type.Args.Length > 0)
            {
                builder.Append('<');
                foreach (var argument in type.Args) builder.Append(RefKey(program, argument, isNew)).Append(',');
                builder.Append('>');
            }
            if (type.GenericParam >= 0) builder.Append('!').Append(type.Code == Et.MVar ? "m" : "t");
            return builder.ToString();
        }

        private string TypeKey(int typeDef, bool isNew)
        {
            if (isNew) return Types.TryGetValue(typeDef, out int oldType) ? "#" + oldType : "?";
            return _oldToNew.ContainsKey(typeDef) ? "#" + typeDef : "?";
        }

        private static string Strings(Il2CppProgram program, Dictionary<ulong, string> strings, int methodIndex)
        {
            ulong address = program.Methods[methodIndex].Address;
            return address != 0 && strings.TryGetValue(address, out var text) ? "\u0001" + text : "";
        }

        private static Dictionary<ulong, string> StringsByFunction(Il2CppProgram program)
        {
            var sets = new Dictionary<ulong, SortedSet<string>>();
            var image = program.Image;
            foreach (var (slot, kind, index) in program.UsageSlots())
            {
                if (kind != Il2CppProgram.UsageKind.StringLiteral) continue;
                string value = program.Meta.OriginalStringLiteral(index);
                foreach (var xRef in image.XRefs.To(slot))
                {
                    if (image.FunctionAt(xRef.Src) is not { } function) continue;
                    if (!sets.TryGetValue(function.Addr, out var set)) sets[function.Addr] = set = new SortedSet<string>(StringComparer.Ordinal);
                    set.Add(value);
                }
            }
            return sets.ToDictionary(pair => pair.Key, pair => string.Join("\u0002", pair.Value));
        }
    }
}
