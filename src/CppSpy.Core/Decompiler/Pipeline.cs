namespace CppSpy.Core.Decompiler;

public static class DecompilerPipeline
{
    public static Result<IrFunction> Lower(BinaryImage image, ulong address, ulong size, ILiftContext? context = null)
    {
        var lifted = new Lifter(image, context).Lift(address, size);
        if (!lifted.IsOk) return lifted;
        var function = lifted.Value!;

        StackFrame.Run(function);
        var controlFlowGraph = new Cfg(function);
        Ssa.Build(function, controlFlowGraph);
        new Optimizer(function).Run();
        return Result<IrFunction>.Ok(function);
    }
}
