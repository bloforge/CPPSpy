namespace CppSpy.Core.Decompiler;

internal sealed class DecompileTimeoutException : InvalidOperationException
{
    public DecompileTimeoutException() : base("it takes too long to decompile") { }
}
