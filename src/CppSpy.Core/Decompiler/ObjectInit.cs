namespace CppSpy.Core.Decompiler;

public sealed record ObjectInit(Expr Created, List<InitMember> Members) : Expr
{
    public override int Bits => 64;
    public override int ChildCount => 1 + Members.Count;
    public override Expr Child(int index) => index == 0 ? Created : Members[index - 1].Value;
    public bool Equals(ObjectInit? other) => other is not null && Created.Equals(other.Created) && Members.SequenceEqual(other.Members);
    public override int GetHashCode() => HashCode.Combine(Created, Members.Count);
}
