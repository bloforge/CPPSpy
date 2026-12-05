namespace CppSpy.Core.Analysis;

public sealed record HookRecord(int Id, HookKind Kind, string Name, string Detail, ulong Target, long[] Offsets, string Key = "", string Input = "", bool Disabled = false, byte[][]? Saved = null);
