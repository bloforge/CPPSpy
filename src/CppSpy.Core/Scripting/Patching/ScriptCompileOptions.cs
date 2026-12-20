using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

public sealed record ScriptCompileOptions
{
    public EmitOptions Emit { get; init; } = new();
}
