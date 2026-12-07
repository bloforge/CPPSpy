namespace CppSpy.Core.Il2Cpp;

public sealed record BuildChange(BuildChangeKind Kind, BuildMemberKind Member, string TypeName, string Name, string Detail, int OldIndex, int NewIndex, int OldType, int NewType);
