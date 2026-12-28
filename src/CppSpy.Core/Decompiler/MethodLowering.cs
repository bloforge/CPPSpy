using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static void Run(LoweringContext context)
    {
        var function = context.Fn;
        SetupParameters(context);

        for (int round = 0; round < 3; round++)
        {
            bool changed = SplitLoadPhis(context);
            changed |= FoldConstantLoads(context);
            new Optimizer(function).Run();
            changed |= RemoveGuards(context);
            changed |= CfgEdit.Simplify(function);
            changed |= CfgEdit.BypassEmptyBlocks(function);
            new Optimizer(function).Run();
            if (!changed) break;
        }

        if (ResolveInterfaceDispatch(context)) { new Optimizer(function).Run(); CfgEdit.Simplify(function); }
        if (NormalizeInductionVars(context)) new Optimizer(function).Run();
        LowerReturns(context);
        ResolveDirectCalls(context);
        new Optimizer(function).Run();
        if (RemoveRedundantTests(context)) { new Optimizer(function).Run(); CfgEdit.Simplify(function); }
        PromoteStackObjects(context);
        new Optimizer(function).Run();
        ForwardStackStores(context);
        if (DemoteStackSlots(context, substituteOnly: true)) new Optimizer(function).Run();
        new Optimizer(function).Run();

        for (int round = 0; round < 6; round++)
        {
            bool changed = InferTypes(context);
            changed |= RecognizeCasts(context);
            changed |= ExpandPackedStores(context);
            changed |= SplitWideConstantStores(context);
            changed |= LowerMemory(context);
            changed |= LowerBlockCopies(context);
            changed |= CollapseStructStores(context);
            changed |= ResolveVirtualCalls(context);
            changed |= MergeConstructors(context);
            changed |= PromoteStackObjects(context);
            changed |= LowerFieldAddressArguments(context);
            new Optimizer(function).Run();
            if (!changed) break;
        }

        for (int extra = 0; extra < 3; extra++)
        {
            bool more = InferTypes(context);
            more |= ExpandPackedStores(context);
            more |= LowerMemory(context);
            more |= LowerBlockCopies(context);
            more |= CollapseStructStores(context);
            more |= PromoteStackObjects(context);
            more |= LowerFieldAddressArguments(context);
            if (!more) break;
            new Optimizer(function).Run();
        }
        RemoveDeadLocalStores(context);
        FinishIndirectCalls(context);
        RemoveUnusedClassInits(context);
        new Optimizer(function).Run();
        CfgEdit.Simplify(function);
        new Optimizer(function).Run();
        ForwardStackStores(context);
        DemoteStackSlots(context);
        new Optimizer(function).Run();
        InferTypes(context);
        NarrowIndexVars(context);
        InferFlagVars(context);
    }
}

public sealed class MethodLifter
{
    public DecompilerEnvironment Env { get; }

    public MethodLifter(DecompilerEnvironment env) => Env = env;

    public Result<LoweringContext> LowerNative(ulong address, ulong size)
    {
        if (size == 0) return Result<LoweringContext>.Fail($"size of function at 0x{address:X} is unknown");
        var lowered = DecompilerPipeline.Lower(Env.Image, address, size, Env.NoReturn);
        if (!lowered.IsOk) return Result<LoweringContext>.Fail(lowered.Error!);
        var program = Env.Program;
        var method = new MethodInfo { Index = -1, TypeIndex = 0, Name = CppSpy.Core.Naming.NativeNames.Unnamed(address), Def = default };
        var signature = new MethodSig { MethodIndex = -1, Name = method.Name, DeclaringType = 0, IsStatic = true, Return = new TypeRef { Code = Et.I8 }, Params = Array.Empty<ParamSig>() };
        var context = new LoweringContext { Env = Env, Fn = lowered.Value!, Method = method, Sig = signature, IsNative = true };
        try { Il2CppLowering.Run(context); }
        catch (Exception expression) when (expression is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            return Result<LoweringContext>.Fail("decompilation failed: " + expression.Message);
        }
        _ = program;
        return Result<LoweringContext>.Ok(context);
    }

    public static int? ResolveUniqueMethod(IReadOnlyDictionary<ulong, List<int>> methodsByAddress, ulong address)
    {
        return methodsByAddress.TryGetValue(address, out var methods) && methods.Count == 1
            ? methods[0]
            : null;
    }

    public static GenericMethodInfo? ResolveGenericMethod(
        IReadOnlyDictionary<ulong, List<GenericMethodInfo>> methodsByAddress,
        ulong address,
        int methodIndex)
    {
        if (!methodsByAddress.TryGetValue(address, out var variants)) return null;

        GenericMethodInfo? match = null;
        foreach (var variant in variants)
        {
            if (variant.MethodDefIndex != methodIndex) continue;
            if (match is not null) return null;
            match = variant;
        }

        return match;
    }

    public Result<LoweringContext> Lower(int methodIndex, Func<ulong, ulong>? sizeOf = null)
    {
        var program = Env.Program;
        if (methodIndex < 0 || methodIndex >= program.Methods.Length) return Result<LoweringContext>.Fail($"no such method {methodIndex}");
        var method = program.Methods[methodIndex];
        ulong address = method.Address != 0 ? method.Address : Env.Model.SharedCodeAddress(methodIndex);
        if (address == 0) return Result<LoweringContext>.Fail($"method {method.Name} has no native code (abstract, interface or stripped)");
        ulong size = sizeOf?.Invoke(address) ?? Env.Image.FunctionAt(address)?.Size ?? 0;
        if (size == 0) return Result<LoweringContext>.Fail($"size of method {method.Name} is unknown");

        GenericMethodInfo? generic = method.Address != 0 ? ResolveGenericMethod(program.GenericMethodsByAddress, address, methodIndex) : null;
        var lowered = DecompilerPipeline.Lower(Env.Image, address, size, Env.NoReturn);
        if (!lowered.IsOk) return Result<LoweringContext>.Fail(lowered.Error!);

        var context = new LoweringContext
        {
            Env = Env,
            Fn = lowered.Value!,
            Method = method,
            Generic = generic,
            Sig = Env.Model.Sig(methodIndex, generic),
        };
        try { Il2CppLowering.Run(context); }
        catch (Exception expression) when (expression is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException)
        {
            return Result<LoweringContext>.Fail("decompilation failed: " + (Environment.GetEnvironmentVariable("CPPSPY_DEBUG") is null ? expression.Message : expression.ToString()));
        }
        if (method.Address == 0 && !IsPlainSharedBody(context.Fn, target => IsReceiverCall(program, Env.GenericOf(target.GenericIndex)))) return Result<LoweringContext>.Fail($"shared generic code of {method.Name} uses runtime type lookups");
        return Result<LoweringContext>.Ok(context);
    }

    private static bool IsReceiverCall(Il2CppProgram program, GenericMethodInfo? generic) =>
        generic is { MethodArgs.Length: 0 } && generic.MethodDefIndex >= 0 && generic.MethodDefIndex < program.Methods.Length && !program.Methods[generic.MethodDefIndex].IsStatic;

    internal static bool IsPlainSharedBody(IrFunction function, Func<ManagedTarget, bool> plainGenericCall)
    {
        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                DecompileBudget.Check();
                switch (statement)
                {
                    case AsmStmt: return false;
                    case StoreStmt store when !store.IsLValue || store.Value is Const: return false;
                    case CallStmt { Target: IndirectTarget }: return false;
                    case CallStmt { Target: ManagedTarget { GenericIndex: >= 0 } target } when !plainGenericCall(target): return false;
                    case Return { Value: Const }: return false;
                    case Assign { Value: ArrayElem }: return false;
                }
                bool raw = false;
                foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, e => raw |= e is Load or NewValue { GenericIndex: >= 0 } or CallExpr { Target: IndirectTarget } || e is CallExpr { Target: ManagedTarget { GenericIndex: >= 0 } target } && !plainGenericCall(target));
                if (raw) return false;
            }
        }
        return true;
    }
}
