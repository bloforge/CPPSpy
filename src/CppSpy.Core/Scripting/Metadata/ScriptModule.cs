namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptModule(string Name, IReadOnlyList<ScriptModuleMethod> Methods);
