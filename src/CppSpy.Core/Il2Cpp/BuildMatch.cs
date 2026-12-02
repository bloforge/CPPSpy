namespace CppSpy.Core.Il2Cpp;

public sealed record MethodMatch(int OldMethod, int NewMethod, string How);

public sealed record BuildMatch(IReadOnlyDictionary<int, int> Types, IReadOnlyDictionary<int, string> TypeHow, IReadOnlyList<MethodMatch> Methods, int NewTypes, int NewMethods);
