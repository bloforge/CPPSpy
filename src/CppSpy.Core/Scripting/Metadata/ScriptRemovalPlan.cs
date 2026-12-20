namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptRemovalPlan(
    string TypeName,
    IReadOnlyList<string> Stopped,
    IReadOnlyList<(ulong Address, byte[] Bytes)> Writes,
    IReadOnlyList<string> Skipped);
