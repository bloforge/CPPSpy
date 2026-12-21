namespace CppSpy.Core.Scripting.Runtime;

public sealed record RuntimeLookupStep(ScriptRuntimeHelper Helper, IReadOnlyList<RuntimeLookupArgument> Arguments);
