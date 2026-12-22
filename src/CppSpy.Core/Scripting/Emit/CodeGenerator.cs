using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

public static class CodeGenerator
{
    public static Result<CompiledMethod> Emit(BoundMethod method, IScriptRuntime runtime, EmitOptions options)
    {
        try
        {
            var trial = options.Data is null ? options : options with { Data = new TrialDataArea() };
            var first = new MethodEmitter(method, runtime, trial, 0, []).Generate();
            var pass = first.RequiredOutgoing > 0 || first.Slots.Count > 0 || options.Data is not null
                ? new MethodEmitter(method, runtime, options, first.RequiredOutgoing, first.Slots).Generate()
                : first;
            return Result<CompiledMethod>.Ok(new CompiledMethod(method.Target, pass.Words, pass.Fixups, pass.FrameSize));
        }
        catch (EmitException exception)
        {
            return Result<CompiledMethod>.Fail(exception.Message);
        }
    }

    private sealed class TrialDataArea : IScriptDataArea
    {
        public ulong Add(byte[] bytes, int alignment) => 0x1000;
    }
}
