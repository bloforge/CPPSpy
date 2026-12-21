namespace CppSpy.Core.Analysis;

public sealed record HookPackEntry(HookKind Kind, string Key, string Name, string Input, bool ClassScript = false);
