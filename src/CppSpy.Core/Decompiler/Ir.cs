namespace CppSpy.Core.Decompiler;

public enum RegClass : byte { Int, Float, Flags, Stack }

public sealed class Var
{
    private static int _nextId;

    public Var(RegClass registerClass, int register, int version = -1)
    {
        Class = registerClass;
        Reg = register;
        Version = version;
        Id = Interlocked.Increment(ref _nextId);
    }

    public int Id { get; }
    public RegClass Class { get; }
    public int Reg { get; }
    public int Version { get; set; }

    public int Bits { get; set; } = 64;

    public CsType Type { get; set; } = CsType.Unknown;

    public Stmt? Def { get; set; }
    public PhiNode? PhiDef { get; set; }
    public bool IsEntry => Def is null && PhiDef is null;

    public string? Name { get; set; }

    public bool IsArch => Version < 0;

    public bool IsMutable { get; set; }

    internal int Round;
    internal bool Live;
    internal Assign? RoundAssign;
    internal PhiNode? RoundPhi;

    public override string ToString() => Class switch
    {
        RegClass.Int => $"{(Reg == 31 ? "sp" : "x" + Reg)}_{Version}",
        RegClass.Float => $"v{Reg}_{Version}",
        RegClass.Flags => $"flags_{Version}",
        _ => $"stk{(Reg < 0 ? "m" + -Reg : Reg.ToString())}_{Version}",
    };
}

public enum CsKind : byte { Unknown, Void, Bool, Int, Float, Double, Ref, Struct, Pointer }

public sealed record CsType(CsKind Kind, string Name = "", int Bits = 0, bool Signed = true, Il2Cpp.TypeRef? Ref = null)
{
    public static readonly CsType Unknown = new(CsKind.Unknown);
    public static readonly CsType Void = new(CsKind.Void, "void");
    public static readonly CsType Bool = new(CsKind.Bool, "bool", 8, false);
    public static readonly CsType Int8 = new(CsKind.Int, "sbyte", 8);
    public static readonly CsType UInt8 = new(CsKind.Int, "byte", 8, false);
    public static readonly CsType Int16 = new(CsKind.Int, "short", 16);
    public static readonly CsType UInt16 = new(CsKind.Int, "ushort", 16, false);
    public static readonly CsType Char = new(CsKind.Int, "char", 16, false);
    public static readonly CsType Int32 = new(CsKind.Int, "int", 32);
    public static readonly CsType UInt32 = new(CsKind.Int, "uint", 32, false);
    public static readonly CsType Int64 = new(CsKind.Int, "long", 64);
    public static readonly CsType UInt64 = new(CsKind.Int, "ulong", 64, false);
    public static readonly CsType IntPtr = new(CsKind.Int, "IntPtr", 64);
    public static readonly CsType Single = new(CsKind.Float, "float", 32);
    public static readonly CsType Double = new(CsKind.Double, "double", 64);
    public static readonly CsType String = new(CsKind.Ref, "string", 64, false);
    public static readonly CsType Object = new(CsKind.Ref, "object", 64, false);

    public bool IsKnown => Kind != CsKind.Unknown;
    public bool IsInteger => Kind is CsKind.Int or CsKind.Bool;
    public bool IsFloating => Kind is CsKind.Float or CsKind.Double;
    public bool IsReference => Kind == CsKind.Ref;
    public bool IsStruct => Kind == CsKind.Struct;
    public int TypeDef => Ref?.TypeDef ?? -1;
}

public enum BinOp : byte { Add, Sub, Mul, SDiv, UDiv, And, Or, Xor, Shl, LShr, AShr, Ror, SMulH, UMulH }

public enum FOp : byte { Add, Sub, Mul, Div, Max, Min, Neg, Abs, Sqrt, Floor, Ceil, Round, Trunc }

public enum Cc : byte { Eq, Ne, Hs, Lo, Mi, Pl, Vs, Vc, Hi, Ls, Ge, Lt, Gt, Le, Al, Nv }

public enum CvtKind : byte { SIntToFloat, UIntToFloat, FloatToSInt, FloatToUInt, FloatToFloat, BitsToFloat, FloatToBits }

public abstract record Expr
{
    public virtual bool Equals(Expr? other)
    {
        DecompileBudget.Check();
        return other is not null && EqualityContract == other.EqualityContract;
    }

    public override int GetHashCode()
    {
        DecompileBudget.Check();
        return EqualityContract.GetHashCode();
    }

    public abstract int Bits { get; }

    public virtual int ChildCount => 0;

    public virtual Expr Child(int index) => throw new ArgumentOutOfRangeException(nameof(index));
}

public sealed record Const(long Value, int Width = 64) : Expr { public override int Bits => Width; }

public sealed record FConst(double Value, bool IsDouble) : Expr { public override int Bits => IsDouble ? 64 : 32; }

public sealed record VarRef(Var Var) : Expr
{
    public override int Bits => Var.Class == RegClass.Float ? Math.Max(32, Var.Bits) : Var.Bits;
}

public sealed record Bin(BinOp Op, Expr A, Expr B, int Width = 64) : Expr
{
    public override int Bits => Width;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}

public enum UnOp : byte { Neg, Not, Clz, Rbit, Rev, Cls }

public sealed record Un(UnOp Op, Expr A, int Width = 64) : Expr
{
    public override int Bits => Width;
    public override int ChildCount => 1;
    public override Expr Child(int index) => A;
}

public sealed record Trunc(Expr A, int Width) : Expr
{
    public override int Bits => Width;
    public override int ChildCount => 1;
    public override Expr Child(int index) => A;
}

public sealed record Ext(bool Signed, int FromBits, Expr A) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => A;
}

public sealed record FBin(FOp Op, Expr A, Expr B, bool IsDouble) : Expr
{
    public override int Bits => IsDouble ? 64 : 32;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}
public sealed record FUn(FOp Op, Expr A, bool IsDouble) : Expr
{
    public override int Bits => IsDouble ? 64 : 32;
    public override int ChildCount => 1;
    public override Expr Child(int index) => A;
}

public sealed record Cvt(CvtKind Kind, Expr A, int ToBits, int FromBits) : Expr
{
    public override int Bits => ToBits;
    public override int ChildCount => 1;
    public override Expr Child(int index) => A;
}

public sealed record Load(Expr Addr, int Bytes, bool Signed = false, bool IsFloat = false) : Expr
{
    public override int ChildCount => 1;
    public override Expr Child(int index) => Addr;
    public override int Bits => Bytes * 8;
}

public sealed record FlagsSub(Expr A, Expr B, int Width) : Expr
{
    public override int Bits => 0;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}

public sealed record FlagsAdd(Expr A, Expr B, int Width) : Expr
{
    public override int Bits => 0;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}

public sealed record FlagsTest(Expr A, Expr B, int Width) : Expr
{
    public override int Bits => 0;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}

public sealed record FlagsFloat(Expr A, Expr B, bool IsDouble) : Expr
{
    public override int Bits => 0;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}

public sealed record FlagsConst(int Nzcv) : Expr { public override int Bits => 0; }

public sealed record FlagsSelect(Expr Cond, Expr IfTrue, Expr IfFalse) : Expr
{
    public override int Bits => 0;
    public override int ChildCount => 3;
    public override Expr Child(int index) => index switch { 0 => Cond, 1 => IfTrue, _ => IfFalse };
}

public sealed record CcOf(Cc Cc, Expr Flags) : Expr
{
    public override int Bits => 1;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Flags;
}

public sealed record Cmp(Cc Cc, Expr A, Expr B, int Width = 64, bool IsFloat = false) : Expr
{
    public override int Bits => 1;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}

public sealed record BoolAnd(Expr A, Expr B) : Expr
{
    public override int Bits => 1;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}
public sealed record BoolOr(Expr A, Expr B) : Expr
{
    public override int Bits => 1;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? A : B;
}
public sealed record BoolNot(Expr A) : Expr
{
    public override int Bits => 1;
    public override int ChildCount => 1;
    public override Expr Child(int index) => A;
}
public sealed record BoolConst(bool Value) : Expr { public override int Bits => 1; }

public sealed record Select(Expr Cond, Expr IfTrue, Expr IfFalse) : Expr
{
    public override int Bits => IfTrue.Bits;
    public override int ChildCount => 3;
    public override Expr Child(int index) => index switch { 0 => Cond, 1 => IfTrue, _ => IfFalse };
}

public sealed record StackAddr(long Offset) : Expr { public override int Bits => 64; }

public sealed record Intrinsic(string Name, List<Expr> Args, int Width = 64) : Expr
{
    public override int ChildCount => Args.Count;
    public override Expr Child(int index) => Args[index];
    public override int Bits => Width;
    public bool Equals(Intrinsic? other) => ReferenceEquals(this, other) || (other is not null && Name == other.Name && Width == other.Width && Args.SequenceEqual(other.Args));
    public override int GetHashCode() => HashCode.Combine(Name, Args.Count, Width);
}

public sealed record Pack(List<Expr> Lanes) : Expr
{
    public override int ChildCount => Lanes.Count;
    public override Expr Child(int index) => Lanes[index];
    public override int Bits => 32 * Lanes.Count;
    public bool Equals(Pack? other) => ReferenceEquals(this, other) || (other is not null && Lanes.SequenceEqual(other.Lanes));
    public override int GetHashCode() => HashCode.Combine(Lanes.Count, Lanes.Count > 0 ? Lanes[0] : null);
}

public sealed record Lane(Expr Vec, int Index) : Expr
{
    public override int Bits => 32;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Vec;
}

public sealed record ClassOf(int TypeIndex, int SlotKind = 1) : Expr { public override int Bits => 64; }

public sealed record TypeObjOf(int TypeIndex) : Expr { public override int Bits => 64; }
public sealed record StringLit(string Value) : Expr { public override int Bits => 64; }
public sealed record MethodInfoOf(int MethodIndex) : Expr { public override int Bits => 64; }

public sealed record MethodSpecOf(int SpecIndex) : Expr { public override int Bits => 64; }
public sealed record FieldInfoOf(int FieldIndex) : Expr { public override int Bits => 64; }
public sealed record NullConst : Expr { public override int Bits => 64; }

public sealed record Undef : Expr { public override int Bits => 64; }

public sealed record FieldAccess(Expr Object, int FieldIndex, int Bytes) : Expr
{
    public override int Bits => Bytes * 8;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Object;
}

public sealed record StaticFieldAccess(int FieldIndex, int Bytes) : Expr { public override int Bits => Bytes * 8; }
public sealed record ArrayElem(Expr Array, Expr Index, int ElemBytes, bool IsFloat = false) : Expr
{
    public override int Bits => ElemBytes * 8;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? Array : Index;
}
public sealed record ArrayLength(Expr Array) : Expr
{
    public override int Bits => 32;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Array;
}
public sealed record StringLength(Expr Str) : Expr
{
    public override int Bits => 32;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Str;
}
public sealed record StringChar(Expr Str, Expr Index) : Expr
{
    public override int Bits => 16;
    public override int ChildCount => 2;
    public override Expr Child(int index) => index == 0 ? Str : Index;
}
public sealed record NewObject(int TypeIndex) : Expr { public override int Bits => 64; }
public sealed record NewArray(int ElementTypeIndex, Expr Length) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Length;
}
public sealed record IsInstOf(Expr Obj, int TypeIndex, bool Throwing) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Obj;
}
public sealed record BoxOf(int TypeIndex, Expr Value) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Value;
}
public sealed record UnboxOf(Expr Obj, int TypeIndex) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Obj;
}
public sealed record DefaultOf(CsType Type) : Expr { public override int Bits => 64; }

public sealed record AddrOf(Expr Inner) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Inner;
}

public sealed record NewValue(CsType Type, int MethodIndex, int GenericIndex, List<Expr> Args) : Expr
{
    public override int ChildCount => Args.Count;
    public override Expr Child(int index) => Args[index];
    public override int Bits => 64;
    public bool Equals(NewValue? other) => ReferenceEquals(this, other) || (other is not null && Type.Equals(other.Type) && MethodIndex == other.MethodIndex && GenericIndex == other.GenericIndex && Args.SequenceEqual(other.Args));
    public override int GetHashCode() => HashCode.Combine(Type, MethodIndex, Args.Count);
}
public sealed record CallExpr(CallTarget Target, List<Expr> Args, int Width = 64) : Expr
{
    public override int ChildCount => Args.Count + (Target is IndirectTarget ? 1 : 0);
    public override Expr Child(int index) => Target is not IndirectTarget indirect ? Args[index] : index == 0 ? indirect.Address : Args[index - 1];
    public override int Bits => Width;
    public bool Equals(CallExpr? other) => ReferenceEquals(this, other) || (other is not null && Width == other.Width && Target.Equals(other.Target) && Args.SequenceEqual(other.Args));
    public override int GetHashCode() => HashCode.Combine(Target, Args.Count, Width);
}

public sealed record NewWithCtor(int TypeIndex, int MethodIndex, List<Expr> Args) : Expr
{
    public override int ChildCount => Args.Count;
    public override Expr Child(int index) => Args[index];
    public override int Bits => 64;
    public bool Equals(NewWithCtor? other) => ReferenceEquals(this, other) || (other is not null && TypeIndex == other.TypeIndex && MethodIndex == other.MethodIndex && Args.SequenceEqual(other.Args));
    public override int GetHashCode() => HashCode.Combine(TypeIndex, MethodIndex, Args.Count);
}

public sealed record MakeStruct(CsType Type, List<Expr> Parts) : Expr
{
    public override int ChildCount => Parts.Count;
    public override Expr Child(int index) => Parts[index];
    public override int Bits => 64;
    public bool Equals(MakeStruct? other) => ReferenceEquals(this, other) || (other is not null && Type.Equals(other.Type) && Parts.SequenceEqual(other.Parts));
    public override int GetHashCode() => HashCode.Combine(Type, Parts.Count);
}

public sealed record StructPart(Expr Struct, int Index, bool IsDouble) : Expr
{
    public override int Bits => IsDouble ? 64 : 32;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Struct;
}

public sealed record InterfaceInvokeData(Expr Obj, int InterfaceType, int Slot) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Obj;
}

public sealed record VirtualInvokeData(Expr Obj, int VtableOffset) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Obj;
}

public sealed record StaticBase(int TypeIndex) : Expr { public override int Bits => 64; }

public sealed record BoxedData(Expr Obj) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Obj;
}

public sealed record UnboxValue(Expr Obj, int Bytes, bool Signed, bool IsFloat) : Expr
{
    public override int Bits => Bytes * 8;
    public override int ChildCount => 1;
    public override Expr Child(int index) => Obj;
}

public abstract record CallTarget;
public sealed record DirectTarget(ulong Address) : CallTarget;
public sealed record ManagedTarget(int MethodIndex, int GenericIndex = -1) : CallTarget;
public sealed record VirtualTarget(int MethodIndex, bool Interface) : CallTarget;
public sealed record IndirectTarget(Expr Address) : CallTarget;
public sealed record NativeTarget(string Name) : CallTarget;

public abstract class Stmt
{
    public ulong Addr { get; set; }
    public Block? Block { get; set; }

    public abstract void MapExprs(Func<Expr, Expr> mapper);

    public abstract IEnumerable<Expr> Operands();

    public abstract void EachOperand(Action<Expr> visitor);

    public virtual IEnumerable<Var> Defs() => Array.Empty<Var>();

    public virtual bool HasSideEffects => false;
}

public sealed class Assign : Stmt
{
    public Assign(Var destination, Expr value) { Dst = destination; Value = value; }
    public Var Dst { get; set; }
    public Expr Value { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) => Value = mapper(Value);
    public override IEnumerable<Expr> Operands() { yield return Value; }
    public override void EachOperand(Action<Expr> visitor) => visitor(Value);
    public override IEnumerable<Var> Defs() { yield return Dst; }
}

public sealed class StoreStmt : Stmt
{
    public StoreStmt(Expr address, Expr value, int bytes, bool isFloat = false) { Address = address; Value = value; Bytes = bytes; IsFloat = isFloat; }

    public bool IsLValue { get; set; }

    public bool CallArgHint { get; set; }
    public Expr Address { get; set; }
    public Expr Value { get; set; }
    public int Bytes { get; }
    public bool IsFloat { get; }
    public override void MapExprs(Func<Expr, Expr> mapper) { Address = mapper(Address); Value = mapper(Value); }
    public override IEnumerable<Expr> Operands() { yield return Address; yield return Value; }
    public override void EachOperand(Action<Expr> visitor) { visitor(Address); visitor(Value); }
    public override bool HasSideEffects => true;
}

public sealed class CallStmt : Stmt
{
    public CallStmt(CallTarget target) { Target = target; }
    public CallTarget Target { get; set; }

    public List<Expr> RegArgs { get; set; } = new();
    public List<Expr> Args { get; set; } = new();
    public List<Var> Outputs { get; set; } = new();
    public bool NoReturn { get; set; }
    public bool IsTailCall { get; set; }

    public long StackBase { get; set; }
    public bool Resolved { get; set; }

    public override void MapExprs(Func<Expr, Expr> mapper)
    {
        if (Target is IndirectTarget indirectTarget) Target = indirectTarget with { Address = mapper(indirectTarget.Address) };
        for (int i = 0; i < RegArgs.Count; i++) RegArgs[i] = mapper(RegArgs[i]);
        for (int i = 0; i < Args.Count; i++) Args[i] = mapper(Args[i]);
    }

    public override IEnumerable<Expr> Operands()
    {
        if (Target is IndirectTarget indirectTarget) yield return indirectTarget.Address;
        foreach (var argument in RegArgs) yield return argument;
        foreach (var otherArgument in Args) yield return otherArgument;
    }

    public override void EachOperand(Action<Expr> visitor)
    {
        if (Target is IndirectTarget indirectTarget) visitor(indirectTarget.Address);
        foreach (var argument in RegArgs) visitor(argument);
        foreach (var otherArgument in Args) visitor(otherArgument);
    }

    public override IEnumerable<Var> Defs() => Outputs;
    public override bool HasSideEffects => true;
}

public abstract class Terminator : Stmt { }

public sealed class Jump : Terminator
{
    public Jump(Block target) => Target = target;
    public Block Target { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) { }
    public override IEnumerable<Expr> Operands() => Array.Empty<Expr>();
    public override void EachOperand(Action<Expr> visitor) { }
}

public sealed class CondJump : Terminator
{
    public CondJump(Expr condition, Block ifTrue, Block ifFalse) { Cond = condition; IfTrue = ifTrue; IfFalse = ifFalse; }
    public Expr Cond { get; set; }
    public Block IfTrue { get; set; }
    public Block IfFalse { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) => Cond = mapper(Cond);
    public override IEnumerable<Expr> Operands() { yield return Cond; }
    public override void EachOperand(Action<Expr> visitor) => visitor(Cond);
}

public sealed class SwitchJump : Terminator
{
    public SwitchJump(Expr value, List<Block> cases, Block @default) { Value = value; Cases = cases; Default = @default; }
    public Expr Value { get; set; }
    public List<Block> Cases { get; set; }
    public Block Default { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) => Value = mapper(Value);
    public override IEnumerable<Expr> Operands() { yield return Value; }
    public override void EachOperand(Action<Expr> visitor) => visitor(Value);
}

public sealed class Return : Terminator
{
    public Return() { }
    public List<Expr> RegValues { get; set; } = new();
    public Expr? Value { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper)
    {
        for (int i = 0; i < RegValues.Count; i++) RegValues[i] = mapper(RegValues[i]);
        if (Value is not null) Value = mapper(Value);
    }
    public override IEnumerable<Expr> Operands()
    {
        foreach (var registerValue in RegValues) yield return registerValue;
        if (Value is not null) yield return Value;
    }

    public override void EachOperand(Action<Expr> visitor)
    {
        foreach (var registerValue in RegValues) visitor(registerValue);
        if (Value is not null) visitor(Value);
    }
}

public sealed class Unreachable : Terminator
{
    public string? Reason { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) { }
    public override IEnumerable<Expr> Operands() => Array.Empty<Expr>();
    public override void EachOperand(Action<Expr> visitor) { }
}

public sealed class IndirectJump : Terminator
{
    public IndirectJump(Expr target) => Target = target;
    public Expr Target { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) => Target = mapper(Target);
    public override IEnumerable<Expr> Operands() { yield return Target; }
    public override void EachOperand(Action<Expr> visitor) => visitor(Target);
}

public sealed class ExprStmt : Stmt
{
    public ExprStmt(Expr value) => Value = value;
    public Expr Value { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) => Value = mapper(Value);
    public override IEnumerable<Expr> Operands() { yield return Value; }
    public override void EachOperand(Action<Expr> visitor) => visitor(Value);
    public override bool HasSideEffects => true;
}

public sealed class ThrowStmt : Terminator
{
    public ThrowStmt(Expr exception) => Exception = exception;
    public Expr Exception { get; set; }
    public override void MapExprs(Func<Expr, Expr> mapper) => Exception = mapper(Exception);
    public override IEnumerable<Expr> Operands() { yield return Exception; }
    public override void EachOperand(Action<Expr> visitor) => visitor(Exception);
}

public sealed class AsmStmt : Stmt
{
    public AsmStmt(string text) => Text = text;
    public string Text { get; }
    public List<Expr> Reads { get; } = new();
    public List<Var> Writes { get; } = new();
    public override void MapExprs(Func<Expr, Expr> mapper)
    {
        for (int i = 0; i < Reads.Count; i++) Reads[i] = mapper(Reads[i]);
    }
    public override IEnumerable<Expr> Operands() => Reads;
    public override void EachOperand(Action<Expr> visitor)
    {
        foreach (var read in Reads) visitor(read);
    }
    public override IEnumerable<Var> Defs() => Writes;
    public override bool HasSideEffects => true;
}

public sealed class PhiNode
{
    public PhiNode(Var destination, Var architecture) { Dst = destination; Arch = architecture; destination.PhiDef = this; }
    public Var Dst { get; set; }

    public Var Arch { get; }
    public Dictionary<Block, Expr> Inputs { get; } = new();
}

public enum HandlerKind { None, Catch, Cleanup }

public sealed class Block
{
    public Block(ulong address) => Addr = address;
    public ulong Addr { get; }
    public int Index { get; set; }
    public List<Stmt> Stmts { get; } = new();
    public List<Block> Preds { get; } = new();
    public List<Block> Succs { get; } = new();
    public List<PhiNode> Phis { get; } = new();
    public Terminator? Term => Stmts.Count > 0 ? Stmts[^1] as Terminator : null;

    public Block? Unwind { get; set; }
    public HandlerKind Handler { get; set; }
    public int CatchType { get; set; } = -1;

    public Block? IDom { get; set; }
    public int Rpo { get; set; } = -1;

    public override string ToString() => $"B{Index}@{Addr:X}";
}

public sealed class IrFunction
{
    public required ulong Addr { get; init; }
    public ulong End { get; set; }
    public List<Block> Blocks { get; } = new();
    public Block Entry => Blocks[0];

    public Dictionary<(RegClass, int), Var> ArchVars { get; } = new();

    public Dictionary<(RegClass, int), Var> EntryVars { get; } = new();

    public int Unliftable { get; set; }
    public List<string> Notes { get; } = new();

    public long? FramePointer { get; set; }

    internal int OptimizerRound;

    public Var Arch(RegClass registerClass, int register)
    {
        if (!ArchVars.TryGetValue((registerClass, register), out var variable)) ArchVars[(registerClass, register)] = variable = new Var(registerClass, register);
        return variable;
    }
}

public static class ExprUtil
{
    public static Expr Map(Expr expression, Func<Expr, Expr> mapper)
    {
        DecompileBudget.Check();
        return mapper(expression.ChildCount == 0 ? expression : MapChildren(expression, mapper));
    }

    private static bool Same(Expr left, Expr right) => ReferenceEquals(left, right);

    private static Expr MapChildren(Expr expression, Func<Expr, Expr> mapper)
    {
        switch (expression)
        {
            case Bin binary:
                {
                    Expr left = Map(binary.A, mapper), right = Map(binary.B, mapper);
                    return Same(left, binary.A) && Same(right, binary.B) ? binary : binary with { A = left, B = right };
                }
            case Load load:
                {
                    Expr child = Map(load.Addr, mapper);
                    return Same(child, load.Addr) ? load : load with { Addr = child };
                }
            case Trunc truncate:
                {
                    Expr child = Map(truncate.A, mapper);
                    return Same(child, truncate.A) ? truncate : truncate with { A = child };
                }
            case Ext extend:
                {
                    Expr child = Map(extend.A, mapper);
                    return Same(child, extend.A) ? extend : extend with { A = child };
                }
            case Cmp compare:
                {
                    Expr left = Map(compare.A, mapper), right = Map(compare.B, mapper);
                    return Same(left, compare.A) && Same(right, compare.B) ? compare : compare with { A = left, B = right };
                }
            case FieldAccess fieldAccess:
                {
                    Expr child = Map(fieldAccess.Object, mapper);
                    return Same(child, fieldAccess.Object) ? fieldAccess : fieldAccess with { Object = child };
                }
            case CallExpr callExpression:
                {
                    var target = callExpression.Target;
                    if (target is IndirectTarget indirect)
                    {
                        var address = Map(indirect.Address, mapper);
                        if (!Same(address, indirect.Address)) target = indirect with { Address = address };
                    }
                    var arguments = MapList(callExpression.Args, mapper);
                    bool same = ReferenceEquals(target, callExpression.Target) && ReferenceEquals(arguments, callExpression.Args);
                    return same ? callExpression : callExpression with { Target = target, Args = arguments };
                }
            case Un unary:
                {
                    Expr child = Map(unary.A, mapper);
                    return Same(child, unary.A) ? unary : unary with { A = child };
                }
            case FBin floatBinary:
                {
                    Expr left = Map(floatBinary.A, mapper), right = Map(floatBinary.B, mapper);
                    return Same(left, floatBinary.A) && Same(right, floatBinary.B) ? floatBinary : floatBinary with { A = left, B = right };
                }
            case FUn floatUnary:
                {
                    Expr child = Map(floatUnary.A, mapper);
                    return Same(child, floatUnary.A) ? floatUnary : floatUnary with { A = child };
                }
            case Cvt convert:
                {
                    Expr child = Map(convert.A, mapper);
                    return Same(child, convert.A) ? convert : convert with { A = child };
                }
            case FlagsSub flagsSub:
                {
                    Expr left = Map(flagsSub.A, mapper), right = Map(flagsSub.B, mapper);
                    return Same(left, flagsSub.A) && Same(right, flagsSub.B) ? flagsSub : flagsSub with { A = left, B = right };
                }
            case FlagsAdd flagsAdd:
                {
                    Expr left = Map(flagsAdd.A, mapper), right = Map(flagsAdd.B, mapper);
                    return Same(left, flagsAdd.A) && Same(right, flagsAdd.B) ? flagsAdd : flagsAdd with { A = left, B = right };
                }
            case FlagsTest flagsTest:
                {
                    Expr left = Map(flagsTest.A, mapper), right = Map(flagsTest.B, mapper);
                    return Same(left, flagsTest.A) && Same(right, flagsTest.B) ? flagsTest : flagsTest with { A = left, B = right };
                }
            case FlagsFloat flagsFloat:
                {
                    Expr left = Map(flagsFloat.A, mapper), right = Map(flagsFloat.B, mapper);
                    return Same(left, flagsFloat.A) && Same(right, flagsFloat.B) ? flagsFloat : flagsFloat with { A = left, B = right };
                }
            case FlagsSelect flagsSelect:
                {
                    Expr condition = Map(flagsSelect.Cond, mapper), whenTrue = Map(flagsSelect.IfTrue, mapper), whenFalse = Map(flagsSelect.IfFalse, mapper);
                    return Same(condition, flagsSelect.Cond) && Same(whenTrue, flagsSelect.IfTrue) && Same(whenFalse, flagsSelect.IfFalse) ? flagsSelect : flagsSelect with { Cond = condition, IfTrue = whenTrue, IfFalse = whenFalse };
                }
            case CcOf conditionOf:
                {
                    Expr child = Map(conditionOf.Flags, mapper);
                    return Same(child, conditionOf.Flags) ? conditionOf : conditionOf with { Flags = child };
                }
            case BoolAnd boolAnd:
                {
                    Expr left = Map(boolAnd.A, mapper), right = Map(boolAnd.B, mapper);
                    return Same(left, boolAnd.A) && Same(right, boolAnd.B) ? boolAnd : boolAnd with { A = left, B = right };
                }
            case BoolOr boolOr:
                {
                    Expr left = Map(boolOr.A, mapper), right = Map(boolOr.B, mapper);
                    return Same(left, boolOr.A) && Same(right, boolOr.B) ? boolOr : boolOr with { A = left, B = right };
                }
            case BoolNot boolNot:
                {
                    Expr child = Map(boolNot.A, mapper);
                    return Same(child, boolNot.A) ? boolNot : boolNot with { A = child };
                }
            case Select selectNode:
                {
                    Expr condition = Map(selectNode.Cond, mapper), whenTrue = Map(selectNode.IfTrue, mapper), whenFalse = Map(selectNode.IfFalse, mapper);
                    return Same(condition, selectNode.Cond) && Same(whenTrue, selectNode.IfTrue) && Same(whenFalse, selectNode.IfFalse) ? selectNode : selectNode with { Cond = condition, IfTrue = whenTrue, IfFalse = whenFalse };
                }
            case Intrinsic intrinsic:
                {
                    var items = MapList(intrinsic.Args, mapper);
                    return ReferenceEquals(items, intrinsic.Args) ? intrinsic : intrinsic with { Args = items };
                }
            case Pack pack:
                {
                    var items = MapList(pack.Lanes, mapper);
                    return ReferenceEquals(items, pack.Lanes) ? pack : pack with { Lanes = items };
                }
            case Lane lane:
                {
                    Expr child = Map(lane.Vec, mapper);
                    return Same(child, lane.Vec) ? lane : lane with { Vec = child };
                }
            case ArrayElem arrayElement:
                {
                    Expr array = Map(arrayElement.Array, mapper), index = Map(arrayElement.Index, mapper);
                    return Same(array, arrayElement.Array) && Same(index, arrayElement.Index) ? arrayElement : arrayElement with { Array = array, Index = index };
                }
            case ArrayLength arrayLength:
                {
                    Expr child = Map(arrayLength.Array, mapper);
                    return Same(child, arrayLength.Array) ? arrayLength : arrayLength with { Array = child };
                }
            case StringLength stringLength:
                {
                    Expr child = Map(stringLength.Str, mapper);
                    return Same(child, stringLength.Str) ? stringLength : stringLength with { Str = child };
                }
            case StringChar stringChar:
                {
                    Expr text = Map(stringChar.Str, mapper), index = Map(stringChar.Index, mapper);
                    return Same(text, stringChar.Str) && Same(index, stringChar.Index) ? stringChar : stringChar with { Str = text, Index = index };
                }
            case NewArray newArray:
                {
                    Expr child = Map(newArray.Length, mapper);
                    return Same(child, newArray.Length) ? newArray : newArray with { Length = child };
                }
            case IsInstOf isInstance:
                {
                    Expr child = Map(isInstance.Obj, mapper);
                    return Same(child, isInstance.Obj) ? isInstance : isInstance with { Obj = child };
                }
            case BoxOf boxOf:
                {
                    Expr child = Map(boxOf.Value, mapper);
                    return Same(child, boxOf.Value) ? boxOf : boxOf with { Value = child };
                }
            case UnboxOf unboxOf:
                {
                    Expr child = Map(unboxOf.Obj, mapper);
                    return Same(child, unboxOf.Obj) ? unboxOf : unboxOf with { Obj = child };
                }
            case NewWithCtor newWithConstructor:
                {
                    var items = MapList(newWithConstructor.Args, mapper);
                    return ReferenceEquals(items, newWithConstructor.Args) ? newWithConstructor : newWithConstructor with { Args = items };
                }
            case NewValue newValue:
                {
                    var items = MapList(newValue.Args, mapper);
                    return ReferenceEquals(items, newValue.Args) ? newValue : newValue with { Args = items };
                }
            case AddrOf addressOf:
                {
                    Expr child = Map(addressOf.Inner, mapper);
                    return Same(child, addressOf.Inner) ? addressOf : addressOf with { Inner = child };
                }
            case MakeStruct makeStruct:
                {
                    var items = MapList(makeStruct.Parts, mapper);
                    return ReferenceEquals(items, makeStruct.Parts) ? makeStruct : makeStruct with { Parts = items };
                }
            case ObjectInit objectInit:
                {
                    var created = Map(objectInit.Created, mapper);
                    var members = objectInit.Members.Select(member => member with { Value = Map(member.Value, mapper) }).ToList();
                    bool same = Same(created, objectInit.Created) && members.Zip(objectInit.Members).All(pair => Same(pair.First.Value, pair.Second.Value));
                    return same ? objectInit : objectInit with { Created = created, Members = members };
                }
            case StructPart structPart:
                {
                    Expr child = Map(structPart.Struct, mapper);
                    return Same(child, structPart.Struct) ? structPart : structPart with { Struct = child };
                }
            case InterfaceInvokeData interfaceData:
                {
                    Expr child = Map(interfaceData.Obj, mapper);
                    return Same(child, interfaceData.Obj) ? interfaceData : interfaceData with { Obj = child };
                }
            case VirtualInvokeData virtualData:
                {
                    Expr child = Map(virtualData.Obj, mapper);
                    return Same(child, virtualData.Obj) ? virtualData : virtualData with { Obj = child };
                }
            case BoxedData boxedData:
                {
                    Expr child = Map(boxedData.Obj, mapper);
                    return Same(child, boxedData.Obj) ? boxedData : boxedData with { Obj = child };
                }
            case UnboxValue unboxValue:
                {
                    Expr child = Map(unboxValue.Obj, mapper);
                    return Same(child, unboxValue.Obj) ? unboxValue : unboxValue with { Obj = child };
                }
            default: return expression;
        }
    }

    private static List<Expr> MapList(List<Expr> items, Func<Expr, Expr> mapper)
    {
        List<Expr>? mapped = null;
        for (int i = 0; i < items.Count; i++)
        {
            var item = Map(items[i], mapper);
            if (mapped is null && Same(item, items[i])) continue;
            mapped ??= items.Take(i).ToList();
            mapped.Add(item);
        }
        return mapped ?? items;
    }

    public static void Visit(Expr expression, Action<Expr> visitor)
    {
        DecompileBudget.Check();
        int count = expression.ChildCount;
        for (int i = 0; i < count; i++) Visit(expression.Child(i), visitor);
        visitor(expression);
    }

    public static bool Any(Expr expression, Func<Expr, bool> predicate)
    {
        DecompileBudget.Check();
        if (predicate(expression)) return true;
        int count = expression.ChildCount;
        for (int i = 0; i < count; i++)
            if (Any(expression.Child(i), predicate)) return true;
        return false;
    }

    public static bool ReadsMemory(Expr expression) =>
        Any(expression, node => node is Load or FieldAccess or StaticFieldAccess or ArrayElem or ArrayLength or StringLength or StringChar or CallExpr or NewWithCtor or NewValue or InterfaceInvokeData or VirtualInvokeData);

    public static bool HasCall(Expr expression) =>
        Any(expression, node => node is CallExpr or NewObject or NewArray or BoxOf or IsInstOf or NewWithCtor or NewValue);

    public static IEnumerable<Expr> Children(Expr expression)
    {
        for (int i = 0; i < expression.ChildCount; i++) yield return expression.Child(i);
    }

    public static void CountVars(Expr expression, Dictionary<Var, int> counts)
    {
        Visit(expression, node =>
        {
            if (node is VarRef variableReference) counts[variableReference.Var] = counts.GetValueOrDefault(variableReference.Var) + 1;
        });
    }
}
