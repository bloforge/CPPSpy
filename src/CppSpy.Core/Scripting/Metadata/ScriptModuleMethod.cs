namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptModuleMethod(ulong Code, bool Instance, IReadOnlyList<ScriptArgument> Arguments);
