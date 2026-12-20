using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

public static class CodeGenerator
{
    public static Result<CompiledMethod> Emit(BoundMethod method, IScriptRuntime runtime, EmitOptions options)
    {
        try
        {
            var first = new MethodEmitter(method, runtime, options, 0).Generate();
            var pass = first.RequiredOutgoing > 0
                ? new MethodEmitter(method, runtime, options, first.RequiredOutgoing).Generate()
                : first;
            return Result<CompiledMethod>.Ok(new CompiledMethod(method.Target, pass.Words, pass.Fixups, pass.FrameSize));
        }
        catch (EmitException exception)
        {
            return Result<CompiledMethod>.Fail(exception.Message);
        }
    }
}
