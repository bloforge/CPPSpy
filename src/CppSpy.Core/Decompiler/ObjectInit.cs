namespace CppSpy.Core.Decompiler;

public sealed record ObjectInit(Expr Created, List<InitMember> Members) : Expr
{
    public override int Bits => 64;
    public bool Equals(ObjectInit? other) => other is not null && Created.Equals(other.Created) && Members.SequenceEqual(other.Members);
    public override int GetHashCode() => HashCode.Combine(Created, Members.Count);
}
