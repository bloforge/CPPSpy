using System.Text.RegularExpressions;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

internal sealed class AntiCheatCandidates
{
    private static readonly Regex Trigger = new(
        @"Application\.Quit|Environment\.Exit|(?:Directory|File)\.Exists|Debugger\.IsAttached|IsDebuggerPresent|TracerPid|ptrace|" +
        @"/su\b|Superuser|android\.su\b|supersu|magisk|RootBeer|" +
        @"^(?:generic_x86|sdk_gphone|google_sdk|Genymotion|VirtualBox|goldfish|ranchu|BlueStacks|LDPlayer|MEmu|Nox(?:Player)?)$|" +
        @"Time\.(?:timeScale|captureFramerate)|GetPackageInfo|GET_SIGNATURES|GET_SIGNING_CERTIFICATES|" +
        @"canDrawOverlays|SYSTEM_ALERT_WINDOW|isAccessibilityServiceEnabled|discord(?:app)?\.com/api/webhooks|api\.telegram\.org/bot",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly Il2CppProgram _program;
    private readonly HashSet<ulong> _addresses = new();

    private AntiCheatCandidates(Il2CppProgram program) => _program = program;

    public static AntiCheatCandidates Find(Il2CppProgram program, MethodDecompiler decompiler, ParallelOptions options)
    {
        var candidates = new AntiCheatCandidates(program);
        var types = candidates.NamedTypes();
        var methods = candidates.NamedMethods(types);
        var targets = methods.Select(index => program.Methods[index].Address).Where(address => address != 0).ToHashSet();
        foreach (var generic in program.GenericMethods)
            if (methods.Contains(generic.MethodDefIndex)) targets.Add(generic.Address);

        var slots = candidates.Slots(types, methods);
        slots.UnionWith(program.Image.Relocations.SlotsOf(slots));
        var roles = decompiler.Environment.Roles;
        var references = new CodeReferences(slots, target => targets.Contains(target) || targets.Contains(roles.Terminal(target)));

        program.Image.FunctionAt(0);
        var addresses = program.Methods.Select(method => method.Address).Where(address => address != 0).Distinct().ToArray();
        var found = new bool[addresses.Length];
        Parallel.For(0, addresses.Length, options, i =>
        {
            ulong size = program.Image.FunctionAt(addresses[i])?.Size ?? 0;
            if (size == 0 || program.Image.ReadAt(addresses[i], (int)Math.Min(size, int.MaxValue)) is not { } code) return;
            found[i] = references.AnyIn(code.Span, addresses[i]);
        });
        for (int i = 0; i < addresses.Length; i++)
            if (found[i]) candidates._addresses.Add(addresses[i]);
        return candidates;
    }

    public bool Contains(MethodInfo method) => _addresses.Contains(method.Address) || StateMachineMatches(method);

    internal static bool IsTrigger(string text) => Trigger.IsMatch(text);

    private bool StateMachineMatches(MethodInfo method)
    {
        string prefix = "<" + method.Name + ">d__";
        foreach (int nested in _program.Types[method.TypeIndex].Nested)
            if (_program.Types[nested].RawName.StartsWith(prefix, StringComparison.Ordinal) && _program.TypeMethods(nested).Any(IsCandidate)) return true;
        return false;
    }

    private bool IsCandidate(int methodIndex) =>
        methodIndex >= 0 && methodIndex < _program.Methods.Length && _addresses.Contains(_program.Methods[methodIndex].Address);

    private HashSet<int> NamedTypes()
    {
        var named = new HashSet<int>();
        for (int typeDef = 0; typeDef < _program.Types.Length; typeDef++)
        {
            if (!IsTrigger(_program.Names.Type(typeDef)) && !HasNamedField(typeDef)) continue;
            AddWithNested(typeDef, named);
        }
        return named;
    }

    private bool HasNamedField(int typeDef)
    {
        foreach (int field in _program.TypeFields(typeDef))
            if (field >= 0 && field < _program.Meta.Fields.Length && IsTrigger(_program.Names.Field(field))) return true;
        return false;
    }

    private void AddWithNested(int typeDef, HashSet<int> named)
    {
        if (!named.Add(typeDef)) return;
        foreach (int method in _program.TypeMethods(typeDef))
            if (method >= 0 && method < _program.Methods.Length) AddAddress(_program.Methods[method]);
        foreach (int nested in _program.Types[typeDef].Nested) AddWithNested(nested, named);
    }

    private HashSet<int> NamedMethods(HashSet<int> types)
    {
        var named = new HashSet<int>();
        foreach (var method in _program.Methods)
        {
            if (method.TypeIndex < 0 || method.TypeIndex >= _program.Types.Length) continue;
            if (types.Contains(method.TypeIndex) || IsTrigger(QualifiedName(method))) named.Add(method.Index);
            if (HasNamedParameter(method)) AddAddress(method);
        }
        return named;
    }

    private string QualifiedName(MethodInfo method)
    {
        string name = _program.Names.Method(method.Index);
        if (name.StartsWith("get_", StringComparison.Ordinal) || name.StartsWith("set_", StringComparison.Ordinal)) name = name[4..];
        return TypeTable.StripArity(_program.Names.Type(method.TypeIndex)) + "." + name;
    }

    private bool HasNamedParameter(MethodInfo method)
    {
        for (int k = 0; k < method.Def.ParameterCount; k++)
        {
            int parameter = method.Def.ParameterStart + k;
            if (parameter < 0 || parameter >= _program.Meta.Parameters.Length) return false;
            if (IsTrigger(_program.Names.Param(parameter, k))) return true;
        }
        return false;
    }

    private void AddAddress(MethodInfo method)
    {
        if (method.Address != 0) _addresses.Add(method.Address);
    }

    private HashSet<ulong> Slots(HashSet<int> types, HashSet<int> methods)
    {
        var literals = new Dictionary<int, bool>();
        var slots = new HashSet<ulong>();
        foreach (var (address, kind, index) in _program.UsageSlots())
        {
            bool matches = kind switch
            {
                Il2CppProgram.UsageKind.StringLiteral => LiteralMatches(literals, index),
                Il2CppProgram.UsageKind.TypeInfo or Il2CppProgram.UsageKind.Type => types.Contains(_program.TypeTable.Get(index).TypeDef),
                Il2CppProgram.UsageKind.MethodDef => methods.Contains(index),
                Il2CppProgram.UsageKind.MethodRef => _program.Spec(index) is { } spec && methods.Contains(spec.MethodDefIndex),
                _ => false,
            };
            if (matches) slots.Add(address);
        }
        return slots;
    }

    private bool LiteralMatches(Dictionary<int, bool> literals, int index)
    {
        if (!literals.TryGetValue(index, out bool matches)) literals[index] = matches = IsTrigger(_program.Meta.GetStringLiteral(index));
        return matches;
    }
}
