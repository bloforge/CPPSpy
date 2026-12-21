namespace CppSpy.Core.Scripting.Emit;

public sealed record EmitOptions
{
    public bool NullChecks { get; init; } = true;

    public int MaxFrameBytes { get; init; } = 4096;

    public IScriptDataArea? Data { get; init; }
}
