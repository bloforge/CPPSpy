namespace CppSpy.Core.Scripting.Runtime;

public sealed record RuntimeLookup(IReadOnlyList<RuntimeLookupStep> Steps, IReadOnlyList<string> Texts, uint MethodToken = 0);
