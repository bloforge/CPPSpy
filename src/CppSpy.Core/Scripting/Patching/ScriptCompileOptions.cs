using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

public sealed record ScriptCompileOptions
{
    public BindOptions Bind { get; init; } = new();

    public EmitOptions Emit { get; init; } = new();

    public ulong DataBase { get; init; }

    public string? Recovered { get; init; }
}
