using System.Globalization;
using System.Text;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Decompiler;

public static class IrPrinter
{
    public static string Print(IrFunction function)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"function 0x{function.Addr:X}");
        foreach (var block in function.Blocks)
        {
            builder.Append($"B{block.Index} @0x{block.Addr:X}");
            if (block.Preds.Count > 0) builder.Append("  <- " + string.Join(", ", block.Preds.Select(p => "B" + p.Index)));
            builder.AppendLine();
            foreach (var phi in block.Phis)
                builder.AppendLine($"    {Name(phi.Dst)} = phi({string.Join(", ", phi.Inputs.Select(i => $"B{i.Key.Index}: {Expr(i.Value)}"))})");
            foreach (var statement in block.Stmts) builder.AppendLine("    " + Stmt(statement));
        }
        return builder.ToString();
    }

    public static string Name(Var variable) => variable.Name ?? variable.ToString();

    public static string Stmt(Stmt statement) => statement switch
    {
        Assign assign => $"{Name(assign.Dst)} = {Expr(assign.Value)}",
        StoreStmt storeStatement => $"*({(storeStatement.IsFloat ? "f" : "u")}{storeStatement.Bytes * 8}*)({Expr(storeStatement.Address)}) = {Expr(storeStatement.Value)}",
        CallStmt callStatement => $"{(callStatement.Outputs.Count > 0 ? "(" + string.Join(", ", callStatement.Outputs.Select(Name)) + ") = " : "")}{(callStatement.IsTailCall ? "tailcall " : "call ")}{Target(callStatement.Target)}({string.Join(", ", (callStatement.Resolved ? callStatement.Args : callStatement.RegArgs).Select(Expr))}){(callStatement.NoReturn ? "  [noreturn]" : "")}",
        Jump jump => $"goto B{jump.Target.Index}",
        CondJump conditionalJump => $"if ({Expr(conditionalJump.Cond)}) goto B{conditionalJump.IfTrue.Index} else B{conditionalJump.IfFalse.Index}",
        SwitchJump switchJump => $"switch ({Expr(switchJump.Value)}) [{string.Join(", ", switchJump.Cases.Select(c => "B" + c.Index))}] default B{switchJump.Default.Index}",
        Return returnStatement => $"return {(returnStatement.Value is null ? string.Join(", ", returnStatement.RegValues.Select(Expr)) : Expr(returnStatement.Value))}",
        IndirectJump indirectJump => $"jump *{Expr(indirectJump.Target)}",
        Unreachable unreachable => $"unreachable{(unreachable.Reason is null ? "" : " // " + unreachable.Reason)}",
        AsmStmt asmStatement => $"asm \"{asmStatement.Text}\"",
        ExprStmt exprStatement => Expr(exprStatement.Value),
        ThrowStmt throwStatement => $"throw {Expr(throwStatement.Exception)}",
        _ => statement.GetType().Name,
    };

    public static string Target(CallTarget callTarget) => callTarget switch
    {
        DirectTarget directTarget => NativeNames.Unnamed(directTarget.Address),
        ManagedTarget managedTarget => $"method#{managedTarget.MethodIndex}",
        VirtualTarget virtualTarget => $"vcall#{virtualTarget.MethodIndex}",
        IndirectTarget indirectTarget => $"*{Expr(indirectTarget.Address)}",
        NativeTarget nativeTarget => nativeTarget.Name,
        _ => "?",
    };

    public static string Expr(Expr expression) => expression switch
    {
        Const constant => constant.Width switch
        {
            32 or 8 or 16 => $"0x{constant.Value:X}:{constant.Width}",
            _ => constant.Value is >= -4096 and <= 4096 ? constant.Value.ToString(CultureInfo.InvariantCulture) : $"0x{constant.Value:X}",
        },
        FConst floatConstant => floatConstant.Value.ToString("R", CultureInfo.InvariantCulture) + (floatConstant.IsDouble ? "d" : "f"),
        VarRef varRef => Name(varRef.Var),
        Bin binary => $"({Expr(binary.A)} {OpText(binary.Op)}{(binary.Width == 64 ? "" : binary.Width.ToString())} {Expr(binary.B)})",
        Un unary => $"{unary.Op}{(unary.Width == 64 ? "" : unary.Width.ToString())}({Expr(unary.A)})",
        Trunc truncate => $"trunc{truncate.Width}({Expr(truncate.A)})",
        Ext extend => $"{(extend.Signed ? "sext" : "zext")}{extend.FromBits}({Expr(extend.A)})",
        FBin floatBinary => $"({Expr(floatBinary.A)} f{floatBinary.Op} {Expr(floatBinary.B)})",
        FUn floatUnary => $"f{floatUnary.Op}({Expr(floatUnary.A)})",
        Cvt convert => $"cvt.{convert.Kind}{convert.FromBits}->{convert.ToBits}({Expr(convert.A)})",
        Load load => $"*({(load.IsFloat ? "f" : load.Signed ? "s" : "u")}{load.Bytes * 8}*)({Expr(load.Addr)})",
        FlagsSub flagsSub => $"flags.sub{flagsSub.Width}({Expr(flagsSub.A)}, {Expr(flagsSub.B)})",
        FlagsAdd flagsAdd => $"flags.add{flagsAdd.Width}({Expr(flagsAdd.A)}, {Expr(flagsAdd.B)})",
        FlagsTest flagsTest => $"flags.test{flagsTest.Width}({Expr(flagsTest.A)}, {Expr(flagsTest.B)})",
        FlagsFloat flagsFloat => $"flags.fcmp({Expr(flagsFloat.A)}, {Expr(flagsFloat.B)})",
        FlagsConst flagsConst => $"flags#{flagsConst.Nzcv:X}",
        FlagsSelect flagsSelect => $"flags.sel({Expr(flagsSelect.Cond)} ? {Expr(flagsSelect.IfTrue)} : {Expr(flagsSelect.IfFalse)})",
        CcOf ccOf => $"{ccOf.Cc.ToString().ToLowerInvariant()}?({Expr(ccOf.Flags)})",
        Cmp compare => $"({Expr(compare.A)} {CcText(compare.Cc)}{(compare.IsFloat ? "f" : "")} {Expr(compare.B)})",
        BoolAnd boolAnd => $"({Expr(boolAnd.A)} && {Expr(boolAnd.B)})",
        BoolOr boolOr => $"({Expr(boolOr.A)} || {Expr(boolOr.B)})",
        BoolNot boolNot => $"!{Expr(boolNot.A)}",
        BoolConst boolConst => boolConst.Value ? "true" : "false",
        Select select => $"({Expr(select.Cond)} ? {Expr(select.IfTrue)} : {Expr(select.IfFalse)})",
        StackAddr stackAddr => stackAddr.Offset >= 0 ? $"&stack[+0x{stackAddr.Offset:X}]" : $"&stack[-0x{-stackAddr.Offset:X}]",
        Intrinsic intrinsic => $"{intrinsic.Name}({string.Join(", ", intrinsic.Args.Select(Expr))})",
        Pack packed => $"pack({string.Join(", ", packed.Lanes.Select(Expr))})",
        Lane laneAccess => $"{Expr(laneAccess.Vec)}.lane{laneAccess.Index}",
        ClassOf classOf => $"class#{classOf.TypeIndex}",
        TypeObjOf typeObjOf => $"typeof#{typeObjOf.TypeIndex}",
        StringLit stringLit => "\"" + stringLit.Value.Replace("\n", "\\n") + "\"",
        MethodInfoOf methodInfoOf => $"methodinfo#{methodInfoOf.MethodIndex}",
        MethodSpecOf methodSpecOf => $"methodspec#{methodSpecOf.SpecIndex}",
        FieldInfoOf fieldInfoOf => $"fieldinfo#{fieldInfoOf.FieldIndex}",
        NullConst => "null",
        FieldAccess fieldAccess => $"{Expr(fieldAccess.Object)}.field#{fieldAccess.FieldIndex}",
        StaticFieldAccess staticFieldAccess => $"static.field#{staticFieldAccess.FieldIndex}",
        ArrayElem arrayElem => $"{Expr(arrayElem.Array)}[{Expr(arrayElem.Index)}]",
        ArrayLength arrayLength => $"{Expr(arrayLength.Array)}.Length",
        StringLength stringLength => $"{Expr(stringLength.Str)}.Length",
        StringChar stringChar => $"{Expr(stringChar.Str)}[{Expr(stringChar.Index)}]",
        NewObject newObject => $"new#{newObject.TypeIndex}",
        NewArray newArray => $"newarray#{newArray.ElementTypeIndex}({Expr(newArray.Length)})",
        IsInstOf isInstOf => $"{(isInstOf.Throwing ? "cast" : "isinst")}#{isInstOf.TypeIndex}({Expr(isInstOf.Obj)})",
        BoxOf boxOf => $"box#{boxOf.TypeIndex}({Expr(boxOf.Value)})",
        UnboxOf unboxOf => $"unbox#{unboxOf.TypeIndex}({Expr(unboxOf.Obj)})",
        CallExpr callExpr => $"{Target(callExpr.Target)}({string.Join(", ", callExpr.Args.Select(Expr))})",
        AddrOf addrOf => $"&{Expr(addrOf.Inner)}",
        NewValue newValue => $"new {newValue.Type.Name}.ctor#{newValue.MethodIndex}({string.Join(", ", newValue.Args.Select(Expr))})",
        DefaultOf defaultOf => $"default({defaultOf.Type.Name})",
        NewWithCtor newWithCtor => $"new#{newWithCtor.TypeIndex}.ctor#{newWithCtor.MethodIndex}({string.Join(", ", newWithCtor.Args.Select(Expr))})",
        MakeStruct makeStruct => $"struct {makeStruct.Type.Name}({string.Join(", ", makeStruct.Parts.Select(Expr))})",
        StructPart structPart => $"{Expr(structPart.Struct)}.part{structPart.Index}",
        InterfaceInvokeData interfaceInvoke => $"ifacedata#{interfaceInvoke.InterfaceType}.slot{interfaceInvoke.Slot}({Expr(interfaceInvoke.Obj)})",
        VirtualInvokeData virtualInvoke => $"vdata[+0x{virtualInvoke.VtableOffset:X}]({Expr(virtualInvoke.Obj)})",
        StaticBase staticBase => $"statics#{staticBase.TypeIndex}",
        BoxedData boxedData => $"&boxed({Expr(boxedData.Obj)})",
        _ => expression.GetType().Name,
    };

    private static string OpText(BinOp op) => op switch
    {
        BinOp.Add => "+",
        BinOp.Sub => "-",
        BinOp.Mul => "*",
        BinOp.SDiv => "/s",
        BinOp.UDiv => "/u",
        BinOp.And => "&",
        BinOp.Or => "|",
        BinOp.Xor => "^",
        BinOp.Shl => "<<",
        BinOp.LShr => ">>u",
        BinOp.AShr => ">>s",
        BinOp.Ror => "ror",
        BinOp.SMulH => "smulh",
        BinOp.UMulH => "umulh",
        _ => op.ToString(),
    };

    private static string CcText(Cc conditionCode) => conditionCode switch
    {
        Cc.Eq => "==",
        Cc.Ne => "!=",
        Cc.Hs => ">=u",
        Cc.Lo => "<u",
        Cc.Hi => ">u",
        Cc.Ls => "<=u",
        Cc.Ge => ">=",
        Cc.Lt => "<",
        Cc.Gt => ">",
        Cc.Le => "<=",
        Cc.Mi => "<0",
        Cc.Pl => ">=0",
        Cc.Vs => "vs",
        Cc.Vc => "vc",
        _ => conditionCode.ToString(),
    };
}
