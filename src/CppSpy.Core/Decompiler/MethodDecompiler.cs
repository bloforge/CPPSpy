using System.Collections.Concurrent;
using System.Diagnostics;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed class MethodDecompiler
{
    private sealed record Cached(LoweringContext? Ctx, List<Node>? Nodes, string? Error);

    private readonly ConcurrentDictionary<int, Lazy<Cached>> _cache = new();
    private readonly Lazy<DecompilerEnvironment> _env;
    private readonly Lazy<MethodLifter> _lifter;
    [ThreadStatic] private static long _deadlineTicks;
    [ThreadStatic] private static int _maxBytes;

    public int MaxBytesInTypeView { get; set; } = 12 * 1024;

    public Il2CppProgram Program { get; }

    public MethodDecompiler(Il2CppProgram program)
    {
        Program = program;
        _env = new Lazy<DecompilerEnvironment>(() => new DecompilerEnvironment(program));
        _lifter = new Lazy<MethodLifter>(() => new MethodLifter(_env.Value));
    }

    public DecompilerEnvironment Environment => _env.Value;

    public void BeginDocument(TimeSpan budget, int maxBytes = 0)
    {
        _deadlineTicks = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        _maxBytes = maxBytes > 0 ? maxBytes : MaxBytesInTypeView;
    }

    public void EndDocument() { _deadlineTicks = 0; _maxBytes = 0; }

    public void Invalidate() => _cache.Clear();

    private bool OverBudget() => _deadlineTicks != 0 && Stopwatch.GetTimestamp() > _deadlineTicks;

    private bool IsDelegateBoilerplate(MethodInfo method) =>
        method.Name is ".ctor" or "Invoke" or "BeginInvoke" or "EndInvoke"
        && Environment.Model.Ancestors(method.TypeIndex).Any(t => Environment.Model.IsSystemType(t, "MulticastDelegate"));

    private sealed record StateMachine(string Kind, string Name, MethodInfo? MoveNext);

    private StateMachine? FindStateMachine(MethodInfo method)
    {
        var typeDef = Program.Meta.Types[method.TypeIndex];
        string prefix = "<" + method.Name + ">d__";
        for (int i = 0; i < typeDef.NestedTypeCount; i++)
        {
            int idx = typeDef.NestedTypesStart + i;
            if (idx < 0 || idx >= Program.Meta.NestedTypes.Length) break;
            int nested = Program.Meta.NestedTypes[idx];
            if (nested < 0 || nested >= Program.Types.Length || !Program.Types[nested].RawName.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (StateMachineKind(nested) is not { } kind) continue;
            var moveNext = Program.TypeMethods(nested)
                .Where(m => m >= 0 && m < Program.Methods.Length)
                .Select(m => Program.Methods[m])
                .FirstOrDefault(m => m.Name == "MoveNext" || m.Name.EndsWith(".MoveNext", StringComparison.Ordinal));
            return new StateMachine(kind, Program.Types[nested].RawName, moveNext is { Address: not 0 } ? moveNext : null);
        }
        return null;
    }

    private string? StateMachineKind(int typeIndex)
    {
        var typeDef = Program.Meta.Types[typeIndex];
        for (int k = 0; k < typeDef.InterfacesCount; k++)
        {
            int ii = typeDef.InterfacesStart + k;
            if (ii < 0 || ii >= Program.Meta.Interfaces.Length) break;
            var interfaceType = Program.TypeTable.Get(Program.Meta.Interfaces[ii]);
            if (interfaceType.TypeDef < 0) continue;
            string name = Program.Types[interfaceType.TypeDef].Name;
            if (name == "IAsyncStateMachine") return "async";
            if (name == "IEnumerator") return "iterator";
        }
        return null;
    }

    private bool WriteStateMachineHeader(ref MethodInfo method, SourceBuilder builder)
    {
        if (FindStateMachine(method) is not { } machine) return false;
        if (machine.MoveNext is null)
        {
            if (machine.Kind != "async") return false;
            Stub(builder, $"async method: the code is in {machine.Name}.MoveNext()");
            return true;
        }
        builder.Line($"// {machine.Kind} method: this is the body of {machine.Name}.MoveNext()");
        method = machine.MoveNext;
        return false;
    }

    private void WriteExceptionHandlers(ulong address, SourceBuilder builder)
    {
        if (Program.Image.FunctionAt(address) is not { } function || function.Addr != address) return;
        var handlers = ExceptionTable.Read(Program.Image, function)
            .GroupBy(r => r.Handler)
            .Select(g => (Handler: g.Key, Start: g.Min(r => r.Start), End: g.Max(r => r.End), IsCatch: g.Any(r => r.IsCatch)));
        foreach (var handler in handlers.OrderBy(h => h.Start))
            builder.Line($"// {(handler.IsCatch ? "catch" : "cleanup")} handler at 0x{handler.Handler:X} for 0x{handler.Start:X}-0x{handler.End:X} is not shown below");
    }

    public bool WriteBody(MethodInfo method, SourceBuilder builder, CSharpWriter writer)
    {
        if (method.Address == 0) return false;
        if (IsDelegateBoilerplate(method)) { Stub(builder, "implemented by the runtime (delegate member)"); return true; }
        if (WriteStateMachineHeader(ref method, builder)) return true;
        WriteExceptionHandlers(method.Address, builder);
        bool wholeType = _deadlineTicks != 0;
        if (wholeType)
        {
            ulong size = Program.Image.FunctionAt(method.Address)?.Size ?? 0;
            if (size > (ulong)(_maxBytes > 0 ? _maxBytes : MaxBytesInTypeView)) { Stub(builder, $"method is large ({size:N0} bytes of code); open it on its own to decompile it"); return true; }
            if (OverBudget() && !_cache.ContainsKey(method.Index)) { Stub(builder, "decompilation time budget for this view was used up; open the method on its own"); return true; }
        }

        var cached = Get(method.Index);
        if (cached.Ctx is null || cached.Nodes is null)
        {
            Stub(builder, "cannot decompile: " + cached.Error);
            return true;
        }
        try
        {
            new BodyEmitter(cached.Ctx, writer, builder).WriteBody(cached.Nodes);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            Stub(builder, "cannot write the body: " + exception.Message);
        }
        return true;
    }

    public bool WriteBodyCpp(MethodInfo method, SourceBuilder builder)
    {
        if (method.Address == 0) return false;
        if (IsDelegateBoilerplate(method)) { Stub(builder, "implemented by the runtime (delegate member)"); return true; }
        if (WriteStateMachineHeader(ref method, builder)) return true;
        WriteExceptionHandlers(method.Address, builder);
        var cached = Get(method.Index);
        if (cached.Ctx is null || cached.Nodes is null) { Stub(builder, "cannot decompile: " + cached.Error); return true; }
        try { new BodyEmitter(cached.Ctx, null, builder, cpp: true).WriteBody(cached.Nodes); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            Stub(builder, "cannot write the body: " + exception.Message);
        }
        return true;
    }

    private static void Stub(SourceBuilder builder, string reason)
    {
        builder.Line("{");
        builder.Indent();
        builder.Line("// " + reason);
        builder.Unindent();
        builder.Line("}");
    }

    private Cached Get(int methodIndex) => _cache.GetOrAdd(methodIndex, mi => new Lazy<Cached>(() => Build(mi))).Value;

    private Cached Build(int methodIndex)
    {
        try
        {
            var lowered = _lifter.Value.Lower(methodIndex);
            if (!lowered.IsOk) return new Cached(null, null, lowered.Error);
            var context = lowered.Value!;
            if (Backend.DuplicateSmallReturns(context.Fn)) { CfgEdit.Simplify(context.Fn); new Optimizer(context.Fn).Run(); }
            Backend.EliminatePhis(context.Fn);
            Backend.Inline(context.Fn);
            Backend.MergeConditions(context.Fn);
            var nodes = new Structurer(context.Fn).Run();
            ForEachRecovery.Run(nodes, context);
            return new Cached(context, nodes, null);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            return new Cached(null, null, exception.Message);
        }
    }

    private readonly ConcurrentDictionary<ulong, Lazy<Cached>> _nativeCache = new();

    public bool WriteNative(Function function, SourceBuilder builder, CSharpWriter? writer) => WriteNativeCore(function, builder, writer, cpp: false);

    public bool WriteNativeCpp(Function function, SourceBuilder builder) => WriteNativeCore(function, builder, null, cpp: true);

    private bool WriteNativeCore(Function function, SourceBuilder builder, CSharpWriter? writer, bool cpp)
    {
        var cached = _nativeCache.GetOrAdd(function.Addr, _ => new Lazy<Cached>(() => BuildNative(function))).Value;
        if (cached.Ctx is null || cached.Nodes is null) { builder.Line("// cannot decompile: " + cached.Error); return false; }
        builder.Line("// Native function with no managed signature: the parameters are guesses from the registers it reads.");
        WriteExceptionHandlers(function.Addr, builder);
        var used = new HashSet<Var>();
        void Scan(IEnumerable<Node> nodes)
        {
            foreach (var n in nodes)
            {
                switch (n)
                {
                    case StmtNode statementNode: foreach (var op in statementNode.Stmt.Operands()) ExprUtil.Visit(op, e => { if (e is VarRef r) used.Add(r.Var); }); break;
                    case IfNode ifNode: ExprUtil.Visit(ifNode.Cond, e => { if (e is VarRef r) used.Add(r.Var); }); Scan(ifNode.Then); if (ifNode.Else is not null) Scan(ifNode.Else); break;
                    case WhileNode whileNode: if (whileNode.Cond is not null) ExprUtil.Visit(whileNode.Cond, e => { if (e is VarRef r) used.Add(r.Var); }); Scan(whileNode.Body); break;
                    case ForEachNode forEachNode: ExprUtil.Visit(forEachNode.Collection, e => { if (e is VarRef r) used.Add(r.Var); }); Scan(forEachNode.Body); break;
                    case DoWhileNode doWhileNode: ExprUtil.Visit(doWhileNode.Cond, e => { if (e is VarRef r) used.Add(r.Var); }); Scan(doWhileNode.Body); break;
                    case ForNode forNode: Scan(forNode.Init); ExprUtil.Visit(forNode.Cond, e => { if (e is VarRef r) used.Add(r.Var); }); Scan(forNode.Step); Scan(forNode.Body); break;
                    case SwitchNode switchNode: ExprUtil.Visit(switchNode.Value, e => { if (e is VarRef r) used.Add(r.Var); }); foreach (var switchCase in switchNode.Cases) Scan(switchCase.Body); if (switchNode.Default is not null) Scan(switchNode.Default); break;
                    case ReturnNode returnNode when returnNode.Value is not null: ExprUtil.Visit(returnNode.Value, e => { if (e is VarRef rr) used.Add(rr.Var); }); break;
                }
            }
        }
        Scan(cached.Nodes);
        bool returns = cached.Ctx.Fn.Blocks.Any(b => b.Term is Return { Value: not null });
        string arguments = string.Join(", ", cached.Ctx.ParamVars.Where(used.Contains).Select(p => (p.Name!.StartsWith('f') ? "float " : "long ") + p.Name));
        builder.Write(returns ? "long " : "void ");
        builder.Ref(function.DisplayName.Length > 0 ? Il2CppLowering.Sanitize(function.DisplayName) : CppSpy.Core.Naming.NativeNames.Unnamed(function.Addr), RefKind.Address, 0);
        builder.Line($"({arguments})");
        try
        {
            new BodyEmitter(cached.Ctx, writer, builder, cpp).WriteBody(cached.Nodes);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            Stub(builder, "cannot write the body: " + exception.Message);
        }
        return true;
    }

    private Cached BuildNative(Function function)
    {
        try
        {
            var lowered = _lifter.Value.LowerNative(function.Addr, function.Size);
            if (!lowered.IsOk) return new Cached(null, null, lowered.Error);
            var context = lowered.Value!;
            Backend.EliminatePhis(context.Fn);
            Backend.Inline(context.Fn);
            Backend.MergeConditions(context.Fn);
            return new Cached(context, new Structurer(context.Fn).Run(), null);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            return new Cached(null, null, exception.Message);
        }
    }

    public string DumpIr(int methodIndex)
    {
        var lowered = _lifter.Value.Lower(methodIndex);
        return lowered.IsOk ? IrPrinter.Print(lowered.Value!.Fn) : "// " + lowered.Error;
    }
}
