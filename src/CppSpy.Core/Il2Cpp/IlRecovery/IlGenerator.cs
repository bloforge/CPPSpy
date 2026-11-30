using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp.IlRecovery;

internal sealed class IlGenerator
{
    private const ulong MaxCodeBytes = 16 * 1024;
    private const int ReportEvery = 500;

    private enum Slot { Void, Int32, Int64, NativeInt, Float32, Float64, Object, ByRef, Struct, Other }

    private sealed record Typed(TypeSignature Signature, Slot Slot, bool Unsigned = false);

    private sealed record Local(CilLocalVariable Variable, Typed Type);

    private sealed record FieldTarget(IFieldDescriptor Descriptor, Typed Type, bool OwnerIsValueType);

    private readonly DummyDllBuilder _builder;
    private readonly LoweringContext _ctx;
    private readonly MethodDefinition _definition;
    private readonly ModuleDefinition _module;
    private readonly Il2CppProgram _p;
    private readonly Il2CppModel _m;
    private readonly CilMethodBody _body = new() { InitializeLocals = true };
    private readonly Dictionary<Var, Local> _locals = new();
    private readonly Typed _int32;
    private readonly Typed _int64;
    private readonly Typed _bool;
    private readonly Typed _single;
    private readonly Typed _double;
    private readonly Typed _object;
    private readonly Typed _string;
    private string? _reason;

    private IlGenerator(DummyDllBuilder builder, LoweringContext context, MethodDefinition definition)
    {
        _builder = builder;
        _ctx = context;
        _definition = definition;
        _module = definition.DeclaringModule!;
        _p = context.P;
        _m = context.Model;
        var factory = _module.CorLibTypeFactory;
        _int32 = new Typed(factory.Int32, Slot.Int32);
        _int64 = new Typed(factory.Int64, Slot.Int64);
        _bool = new Typed(factory.Boolean, Slot.Int32, true);
        _single = new Typed(factory.Single, Slot.Float32);
        _double = new Typed(factory.Double, Slot.Float64);
        _object = new Typed(factory.Object, Slot.Object);
        _string = new Typed(factory.String, Slot.Object);
    }

    private CilInstructionCollection Il => _body.Instructions;

    public static IlRecoveryReport FillBodies(Il2CppProgram program, DummyDllBuilder builder, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var lifter = new MethodLifter(new DecompilerEnvironment(program));
        var report = new IlRecoveryReport();
        var methods = builder.Methods.Where(pair => pair.Value.CilMethodBody is not null).OrderBy(pair => pair.Key).ToList();
        for (int done = 0; done < methods.Count; done++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (methodIndex, definition) = methods[done];
            report.Add(program.MethodDisplay(program.Methods[methodIndex]), Recover(lifter, builder, methodIndex, definition));
            if ((done + 1) % ReportEvery == 0) progress?.Report($"recovering IL... {done + 1} / {methods.Count}");
        }
        return report;
    }

    private static string? Recover(MethodLifter lifter, DummyDllBuilder builder, int methodIndex, MethodDefinition definition)
    {
        var program = lifter.Env.Program;
        var method = program.Methods[methodIndex];
        if (method.Address == 0) return "no native code";
        if (IsGeneric(program, method)) return "generic method or type";
        if (program.Index.KindOf(method.TypeIndex) == TypeKind.Delegate) return "delegate member";
        if ((lifter.Env.Image.FunctionAt(method.Address)?.Size ?? 0) > MaxCodeBytes) return "large method";
        if (Structure(lifter, methodIndex) is not { } structured) return "decompile failed";
        if (structured.Context.Generic is not null) return "generic method or type";

        var generator = new IlGenerator(builder, structured.Context, definition);
        if (!generator.Generate(structured.Nodes)) return generator._reason;

        var stub = definition.CilMethodBody;
        definition.CilMethodBody = generator._body;
        try
        {
            generator._body.ComputeMaxStack();
            generator.Il.OptimizeMacros();
            return null;
        }
        catch (StackImbalanceException)
        {
            definition.CilMethodBody = stub;
            return "stack imbalance";
        }
    }

    private static (LoweringContext Context, List<Node> Nodes)? Structure(MethodLifter lifter, int methodIndex)
    {
        try
        {
            var lowered = lifter.Lower(methodIndex);
            if (!lowered.IsOk) return null;
            var context = lowered.Value!;
            if (Backend.DuplicateSmallReturns(context.Fn)) { CfgEdit.Simplify(context.Fn); new Optimizer(context.Fn).Run(); }
            Backend.EliminatePhis(context.Fn);
            Backend.Inline(context.Fn);
            Backend.MergeConditions(context.Fn);
            return (context, new Structurer(context.Fn).Run());
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or NullReferenceException or InvalidCastException)
        {
            return null;
        }
    }

    private static bool IsGeneric(Il2CppProgram program, MethodInfo method) =>
        method.Def.GenericContainerIndex >= 0 || IsGenericType(program, method.TypeIndex);

    private static bool IsGenericType(Il2CppProgram program, int typeIndex)
    {
        for (int index = typeIndex; index >= 0 && index < program.Types.Length; index = program.Types[index].DeclaringIndex)
            if (program.Types[index].Def.GenericContainerIndex >= 0) return true;
        return false;
    }

    private bool Generate(List<Node> nodes)
    {
        int first = _ctx.Method.IsStatic ? 0 : 1;
        if (_ctx.ParamVars.Count != first + _ctx.Sig.Params.Length || _ctx.Args.Count != _ctx.ParamVars.Count) return Fail("parameter mismatch");

        for (int i = 0; i < nodes.Count; i++)
        {
            bool last = i == nodes.Count - 1;
            bool emitted = nodes[i] switch
            {
                CommentNode => true,
                StmtNode stmtNode => EmitStmt(stmtNode.Stmt),
                ReturnNode returnNode when last => EmitReturn(returnNode.Value),
                ThrowNode throwNode when last => EmitThrow(throwNode.Value),
                ReturnNode or ThrowNode => Fail("code after return"),
                _ => Fail("branches"),
            };
            if (!emitted) return false;
        }

        if (Il.Count > 0 && Il[^1].OpCode.Code is CilCode.Ret or CilCode.Throw) return true;
        if (Of(_ctx.Sig.Return).Slot != Slot.Void) return Fail("no return");
        Il.Add(CilOpCodes.Ret);
        return true;
    }

    private bool Fail(string reason)
    {
        _reason ??= reason;
        return false;
    }

    private Typed? FailValue(string reason)
    {
        _reason ??= reason;
        return null;
    }

    private bool EmitStmt(Stmt statement) => statement switch
    {
        Assign assign => EmitAssign(assign),
        StoreStmt { IsLValue: true } store => EmitStore(store),
        StoreStmt => Fail("raw memory store"),
        ExprStmt exprStmt => EmitDiscard(exprStmt.Value),
        CallStmt => Fail("unresolved call"),
        AsmStmt => Fail("inline asm"),
        _ => Fail("unsupported statement " + statement.GetType().Name),
    };

    private bool EmitReturn(Expr? value)
    {
        var returnType = Of(_ctx.Sig.Return);
        if (returnType.Slot == Slot.Void)
        {
            if (value is not null) return Fail("value returned from void method");
            Il.Add(CilOpCodes.Ret);
            return true;
        }
        if (value is null) return Fail("no return value");
        if (!EmitAs(value, returnType)) return false;
        Il.Add(CilOpCodes.Ret);
        return true;
    }

    private bool EmitThrow(Expr value)
    {
        if (Emit(value, _object) is not { } type) return false;
        if (type.Slot != Slot.Object) return Fail("throw of a non-object");
        Il.Add(CilOpCodes.Throw);
        return true;
    }

    private bool EmitAssign(Assign assign)
    {
        if (assign.Value is Undef) return true;
        int parameter = _ctx.ParamVars.IndexOf(assign.Dst);
        if (parameter >= 0)
        {
            if (!EmitAs(assign.Value, ParameterType(parameter))) return false;
            Il.Add(CilOpCodes.Starg, ParameterAt(parameter));
            return true;
        }
        if (_locals.TryGetValue(assign.Dst, out var local))
        {
            if (!EmitAs(assign.Value, local.Type)) return false;
            Il.Add(CilOpCodes.Stloc, local.Variable);
            return true;
        }

        var hint = HintFor(assign.Dst);
        if (Emit(assign.Value, hint) is not { } actual) return false;
        var type = hint ?? actual;
        if (type.Slot == Slot.Void) return Fail("void value assigned");
        if (!Coerce(actual, type)) return false;
        var variable = new CilLocalVariable(type.Signature);
        _body.LocalVariables.Add(variable);
        _locals[assign.Dst] = new Local(variable, type);
        Il.Add(CilOpCodes.Stloc, variable);
        return true;
    }

    private bool EmitStore(StoreStmt store)
    {
        switch (store.Address)
        {
            case FieldAccess fieldAccess:
                {
                    if (FieldOf(fieldAccess.FieldIndex, isStatic: false) is not { } field) return false;
                    if (!EmitInstance(fieldAccess.Object, field.OwnerIsValueType, load: false)) return false;
                    if (!EmitAs(store.Value, field.Type)) return false;
                    Il.Add(CilOpCodes.Stfld, field.Descriptor);
                    return true;
                }
            case StaticFieldAccess staticField:
                {
                    if (FieldOf(staticField.FieldIndex, isStatic: true) is not { } field) return false;
                    if (!EmitAs(store.Value, field.Type)) return false;
                    Il.Add(CilOpCodes.Stsfld, field.Descriptor);
                    return true;
                }
            default:
                return Fail("store to " + store.Address.GetType().Name);
        }
    }

    private bool EmitDiscard(Expr value)
    {
        if (value is not (CallExpr or NewWithCtor)) return Fail("unsupported statement " + value.GetType().Name);
        if (Emit(value, null) is not { } type) return false;
        if (type.Slot != Slot.Void) Il.Add(CilOpCodes.Pop);
        return true;
    }

    private bool EmitAs(Expr expression, Typed target) => Emit(expression, target) is { } actual && Coerce(actual, target);

    private Typed? Emit(Expr expression, Typed? hint)
    {
        switch (expression)
        {
            case Const constant: return EmitConst(constant, hint);
            case FConst { IsDouble: true } doubleConstant: Il.Add(CilOpCodes.Ldc_R8, doubleConstant.Value); return _double;
            case FConst singleConstant: Il.Add(CilOpCodes.Ldc_R4, (float)singleConstant.Value); return _single;
            case BoolConst boolConstant: Il.Add(CilOpCodes.Ldc_I4, boolConstant.Value ? 1 : 0); return _bool;
            case NullConst: Il.Add(CilOpCodes.Ldnull); return hint is { Slot: Slot.Object } ? hint : _object;
            case StringLit stringLit: Il.Add(CilOpCodes.Ldstr, stringLit.Value); return _string;
            case VarRef varRef: return EmitLoad(varRef.Var);
            case FieldAccess fieldAccess: return EmitField(fieldAccess);
            case StaticFieldAccess staticField: return EmitStaticField(staticField);
            case CallExpr callExpr: return EmitCall(callExpr);
            case NewWithCtor newWithCtor: return EmitNew(newWithCtor);
            case Bin binary: return EmitBinary(binary);
            case Un { Op: UnOp.Neg or UnOp.Not } unary: return EmitUnary(unary);
            case Trunc truncate: return EmitTrunc(truncate);
            case Ext extend: return EmitExt(extend);
            case FBin floatBinary: return EmitFloatBinary(floatBinary);
            case FUn { Op: FOp.Neg } floatNegate: return EmitFloatNegate(floatNegate);
            case Cvt convert: return EmitConvert(convert);
            case Cmp compare: return EmitCompare(compare);
            case BoolNot boolNot:
                if (!EmitAs(boolNot.A, _bool)) return null;
                Il.Add(CilOpCodes.Ldc_I4_0);
                Il.Add(CilOpCodes.Ceq);
                return _bool;
            case ArrayLength arrayLength:
                if (!EmitAs(arrayLength.Array, _object)) return null;
                Il.Add(CilOpCodes.Ldlen);
                Il.Add(CilOpCodes.Conv_I4);
                return _int32;
            default:
                return FailValue("unsupported expression " + expression.GetType().Name);
        }
    }

    private Typed EmitConst(Const constant, Typed? hint)
    {
        long value = constant.Value;
        switch (hint?.Slot)
        {
            case Slot.Object or Slot.ByRef when value == 0:
                Il.Add(CilOpCodes.Ldnull);
                return hint;
            case Slot.Float32 when value == 0:
                Il.Add(CilOpCodes.Ldc_R4, 0f);
                return hint;
            case Slot.Float64 when value == 0:
                Il.Add(CilOpCodes.Ldc_R8, 0d);
                return hint;
            case Slot.Int64:
                Il.Add(CilOpCodes.Ldc_I8, value);
                return hint;
            case Slot.NativeInt:
                Il.Add(CilOpCodes.Ldc_I8, value);
                Il.Add(CilOpCodes.Conv_I);
                return hint;
            case Slot.Int32:
                Il.Add(CilOpCodes.Ldc_I4, unchecked((int)value));
                return hint;
        }
        if (constant.Width > 32)
        {
            Il.Add(CilOpCodes.Ldc_I8, value);
            return _int64;
        }
        Il.Add(CilOpCodes.Ldc_I4, unchecked((int)value));
        return _int32;
    }

    private Typed? EmitLoad(Var variable)
    {
        int parameter = _ctx.ParamVars.IndexOf(variable);
        if (parameter >= 0)
        {
            Il.Add(CilOpCodes.Ldarg, ParameterAt(parameter));
            return ParameterType(parameter);
        }
        if (!_locals.TryGetValue(variable, out var local)) return FailValue("value used before it is set");
        Il.Add(CilOpCodes.Ldloc, local.Variable);
        return local.Type;
    }

    private Typed? EmitField(FieldAccess fieldAccess)
    {
        if (FieldOf(fieldAccess.FieldIndex, isStatic: false) is not { } field) return null;
        if (!EmitInstance(fieldAccess.Object, field.OwnerIsValueType, load: true)) return null;
        Il.Add(CilOpCodes.Ldfld, field.Descriptor);
        return field.Type;
    }

    private Typed? EmitStaticField(StaticFieldAccess staticField)
    {
        if (FieldOf(staticField.FieldIndex, isStatic: true) is not { } field) return null;
        Il.Add(CilOpCodes.Ldsfld, field.Descriptor);
        return field.Type;
    }

    private Typed? EmitCall(CallExpr callExpr)
    {
        int methodIndex;
        switch (callExpr.Target)
        {
            case ManagedTarget { GenericIndex: < 0 } managedTarget: methodIndex = managedTarget.MethodIndex; break;
            case VirtualTarget virtualTarget: methodIndex = virtualTarget.MethodIndex; break;
            case ManagedTarget: return FailValue("generic call");
            default: return FailValue("unresolved call");
        }
        if (methodIndex < 0 || methodIndex >= _p.Methods.Length) return FailValue("unresolved call");
        var callee = _p.Methods[methodIndex];
        if (IsGeneric(_p, callee)) return FailValue("generic call");
        if (_builder.MethodFor(_module, methodIndex) is not { } descriptor) return FailValue("call to a method outside the dump");

        var signature = _m.Sig(methodIndex);
        int first = callee.IsStatic ? 0 : 1;
        if (callExpr.Args.Count != first + signature.Params.Length) return FailValue("argument count mismatch");
        bool valueType = _p.Types[callee.TypeIndex].IsValueType;
        if (!callee.IsStatic && !EmitInstance(callExpr.Args[0], valueType, load: false)) return null;
        for (int i = 0; i < signature.Params.Length; i++)
            if (!EmitAs(callExpr.Args[first + i], Of(signature.Params[i].Type))) return null;
        Il.Add(callee.IsStatic || valueType ? CilOpCodes.Call : CilOpCodes.Callvirt, descriptor);
        return Of(signature.Return);
    }

    private Typed? EmitNew(NewWithCtor newWithCtor)
    {
        if (newWithCtor.MethodIndex < 0 || newWithCtor.MethodIndex >= _p.Methods.Length) return FailValue("unresolved constructor");
        var constructor = _p.Methods[newWithCtor.MethodIndex];
        var type = _p.TypeTable.Get(newWithCtor.TypeIndex);
        if (type.TypeDef != constructor.TypeIndex || constructor.IsStatic) return FailValue("unresolved constructor");
        if (IsGeneric(_p, constructor)) return FailValue("generic call");
        if (_p.Types[constructor.TypeIndex].IsValueType) return FailValue("value type constructor");
        if (_builder.MethodFor(_module, newWithCtor.MethodIndex) is not { } descriptor) return FailValue("call to a method outside the dump");

        var signature = _m.Sig(newWithCtor.MethodIndex);
        if (newWithCtor.Args.Count != signature.Params.Length) return FailValue("argument count mismatch");
        for (int i = 0; i < signature.Params.Length; i++)
            if (!EmitAs(newWithCtor.Args[i], Of(signature.Params[i].Type))) return null;
        Il.Add(CilOpCodes.Newobj, descriptor);
        return Of(type);
    }

    private bool EmitInstance(Expr instance, bool valueType, bool load)
    {
        if (valueType && instance is VarRef { Var: var variable })
        {
            if (_locals.TryGetValue(variable, out var local) && local.Type.Slot == Slot.Struct)
            {
                Il.Add(CilOpCodes.Ldloca, local.Variable);
                return true;
            }
            int parameter = _ctx.ParamVars.IndexOf(variable);
            if (parameter >= 0 && ParameterType(parameter).Slot == Slot.Struct)
            {
                Il.Add(CilOpCodes.Ldarga, ParameterAt(parameter));
                return true;
            }
        }
        if (Emit(instance, null) is not { } type) return false;
        bool accepted = valueType
            ? type.Slot == Slot.ByRef || (load && type.Slot == Slot.Struct)
            : type.Slot == Slot.Object;
        return accepted || Fail("member access on " + type.Slot);
    }

    private Typed? EmitBinary(Bin binary)
    {
        CilOpCode? opCode = binary.Op switch
        {
            BinOp.Add => CilOpCodes.Add,
            BinOp.Sub => CilOpCodes.Sub,
            BinOp.Mul => CilOpCodes.Mul,
            BinOp.SDiv => CilOpCodes.Div,
            BinOp.UDiv => CilOpCodes.Div_Un,
            BinOp.And => CilOpCodes.And,
            BinOp.Or => CilOpCodes.Or,
            BinOp.Xor => CilOpCodes.Xor,
            BinOp.Shl => CilOpCodes.Shl,
            BinOp.LShr => CilOpCodes.Shr_Un,
            BinOp.AShr => CilOpCodes.Shr,
            _ => null,
        };
        if (opCode is null) return FailValue("unsupported operator " + binary.Op);
        var type = binary.Width > 32 ? _int64 : _int32;
        bool shift = binary.Op is BinOp.Shl or BinOp.LShr or BinOp.AShr;
        if (!EmitAs(binary.A, type) || !EmitAs(binary.B, shift ? _int32 : type)) return null;
        Il.Add(opCode.Value);
        return type;
    }

    private Typed? EmitUnary(Un unary)
    {
        var type = unary.Width > 32 ? _int64 : _int32;
        if (!EmitAs(unary.A, type)) return null;
        Il.Add(unary.Op == UnOp.Neg ? CilOpCodes.Neg : CilOpCodes.Not);
        return type;
    }

    private Typed? EmitTrunc(Trunc truncate)
    {
        CilOpCode? opCode = truncate.Width switch { 32 => CilOpCodes.Conv_I4, 16 => CilOpCodes.Conv_U2, 8 => CilOpCodes.Conv_U1, _ => null };
        if (opCode is null) return FailValue($"truncation to {truncate.Width} bits");
        if (!EmitAs(truncate.A, truncate.A.Bits > 32 ? _int64 : _int32)) return null;
        Il.Add(opCode.Value);
        return truncate.Width == 32 ? _int32 : _int32 with { Unsigned = true };
    }

    private Typed? EmitExt(Ext extend)
    {
        if (extend.FromBits is not (8 or 16 or 32 or 64)) return FailValue($"extension from {extend.FromBits} bits");
        if (!EmitAs(extend.A, extend.FromBits > 32 ? _int64 : _int32)) return null;
        if (extend.FromBits == 64) return _int64;
        if (extend.FromBits == 8) Il.Add(extend.Signed ? CilOpCodes.Conv_I1 : CilOpCodes.Conv_U1);
        if (extend.FromBits == 16) Il.Add(extend.Signed ? CilOpCodes.Conv_I2 : CilOpCodes.Conv_U2);
        Il.Add(extend.Signed ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8);
        return _int64;
    }

    private Typed? EmitFloatBinary(FBin floatBinary)
    {
        CilOpCode? opCode = floatBinary.Op switch
        {
            FOp.Add => CilOpCodes.Add,
            FOp.Sub => CilOpCodes.Sub,
            FOp.Mul => CilOpCodes.Mul,
            FOp.Div => CilOpCodes.Div,
            _ => null,
        };
        if (opCode is null) return FailValue("unsupported float operator " + floatBinary.Op);
        var type = floatBinary.IsDouble ? _double : _single;
        if (!EmitAs(floatBinary.A, type) || !EmitAs(floatBinary.B, type)) return null;
        Il.Add(opCode.Value);
        return type;
    }

    private Typed? EmitFloatNegate(FUn floatNegate)
    {
        var type = floatNegate.IsDouble ? _double : _single;
        if (!EmitAs(floatNegate.A, type)) return null;
        Il.Add(CilOpCodes.Neg);
        return type;
    }

    private Typed? EmitConvert(Cvt convert)
    {
        var integer = convert.FromBits > 32 ? _int64 : _int32;
        var floating = convert.FromBits > 32 ? _double : _single;
        switch (convert.Kind)
        {
            case CvtKind.SIntToFloat or CvtKind.UIntToFloat:
                if (!EmitAs(convert.A, integer)) return null;
                if (convert.Kind == CvtKind.UIntToFloat) Il.Add(CilOpCodes.Conv_R_Un);
                Il.Add(convert.ToBits > 32 ? CilOpCodes.Conv_R8 : CilOpCodes.Conv_R4);
                return convert.ToBits > 32 ? _double : _single;
            case CvtKind.FloatToSInt or CvtKind.FloatToUInt:
                if (!EmitAs(convert.A, floating)) return null;
                bool signed = convert.Kind == CvtKind.FloatToSInt;
                Il.Add(convert.ToBits > 32 ? (signed ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8) : (signed ? CilOpCodes.Conv_I4 : CilOpCodes.Conv_U4));
                return convert.ToBits > 32 ? _int64 : _int32;
            case CvtKind.FloatToFloat:
                if (!EmitAs(convert.A, floating)) return null;
                Il.Add(convert.ToBits > 32 ? CilOpCodes.Conv_R8 : CilOpCodes.Conv_R4);
                return convert.ToBits > 32 ? _double : _single;
            default:
                return FailValue("bit cast");
        }
    }

    private Typed? EmitCompare(Cmp compare)
    {
        if (compare.IsFloat)
        {
            var floating = compare.Width > 32 ? _double : _single;
            if (!EmitAs(compare.A, floating) || !EmitAs(compare.B, floating)) return null;
            return CompareOps(compare.Cc, isFloat: true);
        }
        if (Emit(compare.A, null) is not { } left) return null;
        if (left.Slot is Slot.Object or Slot.ByRef)
        {
            if (compare.Cc is not (Cc.Eq or Cc.Ne)) return FailValue("ordered reference compare");
            if (!EmitAs(compare.B, left)) return null;
            return CompareOps(compare.Cc, isFloat: false);
        }
        var type = compare.Width > 32 ? _int64 : _int32;
        if (!Coerce(left, type) || !EmitAs(compare.B, type)) return null;
        return CompareOps(compare.Cc, isFloat: false);
    }

    private Typed? CompareOps(Cc cc, bool isFloat)
    {
        (CilOpCode OpCode, bool Negate)? ops = (cc, isFloat) switch
        {
            (Cc.Eq, _) => (CilOpCodes.Ceq, false),
            (Cc.Ne, _) => (CilOpCodes.Ceq, true),
            (Cc.Gt, _) => (CilOpCodes.Cgt, false),
            (Cc.Lt, _) => (CilOpCodes.Clt, false),
            (Cc.Ge, false) => (CilOpCodes.Clt, true),
            (Cc.Le, false) => (CilOpCodes.Cgt, true),
            (Cc.Ge, true) => (CilOpCodes.Clt_Un, true),
            (Cc.Le, true) => (CilOpCodes.Cgt_Un, true),
            (Cc.Hi, false) => (CilOpCodes.Cgt_Un, false),
            (Cc.Lo, false) => (CilOpCodes.Clt_Un, false),
            (Cc.Hs, false) => (CilOpCodes.Clt_Un, true),
            (Cc.Ls, false) => (CilOpCodes.Cgt_Un, true),
            _ => null,
        };
        if (ops is not { } chosen) return FailValue("unsupported condition " + cc);
        Il.Add(chosen.OpCode);
        if (chosen.Negate)
        {
            Il.Add(CilOpCodes.Ldc_I4_0);
            Il.Add(CilOpCodes.Ceq);
        }
        return _bool;
    }

    private bool Coerce(Typed actual, Typed target)
    {
        if (actual.Slot == target.Slot)
            return actual.Slot is not (Slot.Struct or Slot.Other) || actual.Signature.FullName == target.Signature.FullName || Fail("struct type mismatch");
        CilOpCode? opCode = (actual.Slot, target.Slot) switch
        {
            (Slot.Int32, Slot.Int64) => actual.Unsigned ? CilOpCodes.Conv_U8 : CilOpCodes.Conv_I8,
            (Slot.NativeInt, Slot.Int64) => CilOpCodes.Conv_I8,
            (Slot.Int32 or Slot.Int64, Slot.NativeInt) => actual.Unsigned ? CilOpCodes.Conv_U : CilOpCodes.Conv_I,
            (Slot.Int64 or Slot.NativeInt, Slot.Int32) => CilOpCodes.Conv_I4,
            (Slot.Float32, Slot.Float64) => CilOpCodes.Conv_R8,
            (Slot.Float64, Slot.Float32) => CilOpCodes.Conv_R4,
            _ => null,
        };
        if (opCode is null) return Fail($"type mismatch {actual.Slot} to {target.Slot}");
        Il.Add(opCode.Value);
        return true;
    }

    private FieldTarget? FieldOf(int fieldIndex, bool isStatic)
    {
        int owner = _p.Index.FieldOwner(fieldIndex);
        if (owner < 0) return Missing("field outside the dump");
        if (IsGenericType(_p, owner)) return Missing("field of a generic type");
        if (_builder.FieldFor(_module, fieldIndex) is not { } descriptor) return Missing("field outside the dump");
        bool fieldIsStatic = ((FieldAttributes)_p.FieldAttributes(fieldIndex) & FieldAttributes.Static) != 0;
        if (fieldIsStatic != isStatic) return Missing("static field mismatch");
        return new FieldTarget(descriptor, Of(_p.TypeTable.Get(_p.Meta.Fields[fieldIndex].TypeIndex)), _p.Types[owner].IsValueType);
    }

    private FieldTarget? Missing(string reason)
    {
        _reason ??= reason;
        return null;
    }

    private Parameter ParameterAt(int index)
    {
        if (_ctx.Method.IsStatic) return _definition.Parameters[index];
        return index == 0 ? _definition.Parameters.ThisParameter! : _definition.Parameters[index - 1];
    }

    private Typed ParameterType(int index) => Of(_ctx.Args[index].Type);

    private Typed Of(TypeRef type)
    {
        var csType = _m.ToCs(type);
        return new Typed(_builder.ToSignature(_module, type), SlotOf(csType), !csType.Signed);
    }

    private Typed? HintFor(Var variable)
    {
        var type = _ctx.Types.TryGetValue(variable, out var knownType) && knownType.IsKnown ? knownType : variable.Type;
        if (OfCs(type) is { Slot: not (Slot.Other or Slot.Void) } typed) return typed;
        if (variable.Class == RegClass.Float) return variable.Bits == 64 ? _double : _single;
        return null;
    }

    private Typed? OfCs(CsType type)
    {
        if (type.Ref is { } typeRef) return Of(typeRef);
        var factory = _module.CorLibTypeFactory;
        TypeSignature? signature = type.Kind switch
        {
            CsKind.Bool => factory.Boolean,
            CsKind.Int when type.Name == "IntPtr" => factory.IntPtr,
            CsKind.Int when type.Name == "UIntPtr" => factory.UIntPtr,
            CsKind.Int when type.Name == "char" => factory.Char,
            CsKind.Int => (type.Bits, type.Signed) switch
            {
                (8, true) => factory.SByte,
                (8, false) => factory.Byte,
                (16, true) => factory.Int16,
                (16, false) => factory.UInt16,
                (32, true) => factory.Int32,
                (32, false) => factory.UInt32,
                (64, true) => factory.Int64,
                (64, false) => factory.UInt64,
                _ => null,
            },
            CsKind.Float => factory.Single,
            CsKind.Double => factory.Double,
            CsKind.Ref => type.Name == "string" ? factory.String : factory.Object,
            _ => null,
        };
        return signature is null ? null : new Typed(signature, SlotOf(type), !type.Signed);
    }

    private static Slot SlotOf(CsType type) => type.Kind switch
    {
        CsKind.Void => Slot.Void,
        CsKind.Bool => Slot.Int32,
        CsKind.Int when type.Name is "IntPtr" or "UIntPtr" => Slot.NativeInt,
        CsKind.Int => type.Bits > 32 ? Slot.Int64 : Slot.Int32,
        CsKind.Float => Slot.Float32,
        CsKind.Double => Slot.Float64,
        CsKind.Ref => Slot.Object,
        CsKind.Struct => Slot.Struct,
        CsKind.Pointer => type.Ref is { ByRef: true } ? Slot.ByRef : Slot.NativeInt,
        _ => Slot.Other,
    };
}
