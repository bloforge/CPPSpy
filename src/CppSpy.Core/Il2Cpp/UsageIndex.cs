using CppSpy.Core.Arch;
using System.Collections.Concurrent;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public sealed class UsageIndex
{
    private readonly Il2CppProgram _program;
    private readonly Dictionary<int, List<Use>> _methods = new();
    private readonly Dictionary<int, List<Use>> _strings = new();
    private readonly Dictionary<int, List<Use>> _types = new();
    private readonly Dictionary<int, List<Use>> _fieldReferences = new();
    private Dictionary<int, List<Use>>? _fieldAccesses;

    private readonly XRefIndex _xRefs;

    private UsageIndex(Il2CppProgram program)
    {
        _program = program;
        _xRefs = program.Image.XRefs;
    }

    public Il2CppProgram Program => _program;
    public bool IsCurrentFor(BinaryImage image) => ReferenceEquals(image.Il2Cpp, _program) && ReferenceEquals(image.XRefs, _xRefs);
    public bool HasFieldAccesses => _fieldAccesses is not null;
    public int MethodsScanned { get; private set; }
    public int MethodsFailed { get; private set; }

    public static UsageIndex Build(Il2CppProgram program, CancellationToken cancellationToken = default)
    {
        var index = new UsageIndex(program);
        var image = program.Image;
        foreach (var (slot, kind, value) in program.UsageSlots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = kind switch
            {
                Il2CppProgram.UsageKind.StringLiteral => (index._strings, value),
                Il2CppProgram.UsageKind.TypeInfo or Il2CppProgram.UsageKind.Type => (index._types, TypeDefOf(program, value)),
                Il2CppProgram.UsageKind.MethodDef => (index._methods, value),
                Il2CppProgram.UsageKind.MethodRef => (index._methods, program.Spec(value)?.MethodDefIndex ?? -1),
                Il2CppProgram.UsageKind.FieldInfo => (index._fieldReferences, FieldOf(program, value)),
                _ => (null, -1),
            };
            if (target.Item1 is not { } table || target.Item2 < 0) continue;
            foreach (var xRef in image.XRefs.To(slot)) Add(table, target.Item2, new Use(xRef.Src, FunctionOf(image, xRef.Src), UseKind.Reference));
        }

        foreach (var method in program.Methods)
            if (method.Address != 0) AddCalls(index, image, method.Index, method.Address);
        foreach (var generic in program.GenericMethods)
            AddCalls(index, image, generic.MethodDefIndex, generic.Address);

        foreach (var table in new[] { index._methods, index._strings, index._types, index._fieldReferences })
            foreach (var uses in table.Values) uses.Sort((left, right) => left.Site.CompareTo(right.Site));
        return index;
    }

    public IReadOnlyList<Use> MethodUses(int methodIndex) => _methods.GetValueOrDefault(methodIndex) ?? (IReadOnlyList<Use>)Array.Empty<Use>();

    public IReadOnlyList<Use> StringUses(int literalIndex) => _strings.GetValueOrDefault(literalIndex) ?? (IReadOnlyList<Use>)Array.Empty<Use>();

    public IReadOnlyList<Use> TypeUses(int typeDef) => _types.GetValueOrDefault(typeDef) ?? (IReadOnlyList<Use>)Array.Empty<Use>();

    public IReadOnlyList<Use> FieldUses(int fieldIndex)
    {
        var references = _fieldReferences.GetValueOrDefault(fieldIndex) ?? new List<Use>();
        var accesses = _fieldAccesses?.GetValueOrDefault(fieldIndex) ?? new List<Use>();
        return references.Concat(accesses).OrderBy(u => u.Site).ToList();
    }

    public void ScanFieldAccesses(MethodDecompiler decompiler, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArchGate.Require(_program.Image, "field access scan");
        var lifter = new MethodLifter(decompiler.Environment);
        var methods = _program.Methods.Where(m => m.Address != 0).GroupBy(m => m.Address).Select(g => g.First().Index).ToList();
        var found = new ConcurrentBag<(int Field, Use Use)>();
        int done = 0, failed = 0;
        var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, System.Environment.ProcessorCount - 1) };
        Parallel.ForEach(methods, options, methodIndex =>
        {
            if (!TryLower(lifter, methodIndex, cancellationToken, out var function)) Interlocked.Increment(ref failed);
            else CollectFieldAccesses(function!, found);
            int count = Interlocked.Increment(ref done);
            if (count % 500 == 0) progress?.Report($"scanning field accesses: {count:N0} of {methods.Count:N0} methods");
        });

        var accesses = new Dictionary<int, List<Use>>();
        foreach (var (field, use) in found) Add(accesses, field, use);
        foreach (var uses in accesses.Values) uses.Sort((left, right) => left.Site.CompareTo(right.Site));
        _fieldAccesses = accesses;
        MethodsScanned = methods.Count;
        MethodsFailed = failed;
    }

    private static bool TryLower(MethodLifter lifter, int methodIndex, CancellationToken cancellationToken, out IrFunction? function)
    {
        function = null;
        try
        {
            var lowered = DecompileBudget.Run(DecompileBudget.PerMethod, cancellationToken, () => lifter.Lower(methodIndex));
            if (!lowered.IsOk) return false;
            function = lowered.Value!.Fn;
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            return false;
        }
    }

    private static void CollectFieldAccesses(IrFunction function, ConcurrentBag<(int Field, Use Use)> found)
    {
        void Reads(Expr expression, ulong site)
        {
            ExprUtil.Visit(expression, node =>
            {
                switch (node)
                {
                    case FieldAccess fieldAccess: found.Add((fieldAccess.FieldIndex, new Use(site, function.Addr, UseKind.Read))); break;
                    case StaticFieldAccess staticAccess: found.Add((staticAccess.FieldIndex, new Use(site, function.Addr, UseKind.Read))); break;
                }
            });
        }

        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                ulong site = statement.Addr;
                switch (statement)
                {
                    case StoreStmt { IsLValue: true, Address: FieldAccess target } store:
                        found.Add((target.FieldIndex, new Use(site, function.Addr, UseKind.Write)));
                        Reads(target.Object, site);
                        Reads(store.Value, site);
                        break;
                    case StoreStmt { IsLValue: true, Address: StaticFieldAccess staticTarget } staticStore:
                        found.Add((staticTarget.FieldIndex, new Use(site, function.Addr, UseKind.Write)));
                        Reads(staticStore.Value, site);
                        break;
                    default:
                        foreach (var operand in statement.Operands()) Reads(operand, site);
                        break;
                }
            }
        }
    }

    private static void AddCalls(UsageIndex index, BinaryImage image, int methodIndex, ulong address)
    {
        foreach (var xRef in image.XRefs.To(address))
        {
            if (xRef.Kind == XRefKind.Data) continue;
            ulong caller = FunctionOf(image, xRef.Src);
            if (xRef.Kind == XRefKind.Jump && caller == address) continue;
            Add(index._methods, methodIndex, new Use(xRef.Src, caller, UseKind.Call));
        }
    }

    private static int TypeDefOf(Il2CppProgram program, int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= program.TypeTable.Count) return -1;
        int typeDef = program.TypeTable.Get(typeIndex).TypeDef;
        return typeDef >= 0 && typeDef < program.Types.Length ? typeDef : -1;
    }

    private static int FieldOf(Il2CppProgram program, int fieldRefIndex)
    {
        if (fieldRefIndex < 0 || fieldRefIndex >= program.Meta.FieldRefs.Length) return -1;
        var fieldRef = program.Meta.FieldRefs[fieldRefIndex];
        int typeDef = TypeDefOf(program, fieldRef.TypeIndex);
        if (typeDef < 0 || fieldRef.FieldIndex < 0) return -1;
        int field = program.Meta.Types[typeDef].FieldStart + fieldRef.FieldIndex;
        return field < program.Meta.Fields.Length ? field : -1;
    }

    private static ulong FunctionOf(BinaryImage image, ulong address) => image.FunctionAt(address)?.Addr ?? 0;

    private static void Add(Dictionary<int, List<Use>> table, int key, Use use)
    {
        if (!table.TryGetValue(key, out var list)) table[key] = list = new List<Use>();
        list.Add(use);
    }
}
