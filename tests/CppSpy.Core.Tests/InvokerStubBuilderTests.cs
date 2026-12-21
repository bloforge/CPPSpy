using CppSpy.Core.Arch;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class InvokerStubBuilderTests
{
    private static List<string> Text(uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BitConverter.GetBytes(words[i]).CopyTo(bytes, i * 4);
        return Arm64Disassembler.Disassemble(bytes, 0x1000).Select(i => i.OpStr is { Length: > 0 } operand ? $"{i.Mnemonic} {operand}" : i.Mnemonic).ToList();
    }

    [Fact]
    public void VoidInstanceMethodWithoutArgumentsTailCallsWithThisAndMethodInfo()
    {
        var stub = InvokerStubBuilder.Build(true, []).Value!;

        Assert.Equal(new[] { "mov x9, x0", "mov x10, x3", "mov x12, x1", "mov x0, x2", "mov x1, x12", "br x9" }, Text(stub));
    }

    [Fact]
    public void ReferenceArgumentIsPassedFromTheArgumentArray()
    {
        var stub = InvokerStubBuilder.Build(true, [new ScriptArgument(ScriptArgumentKind.Reference)]).Value!;

        Assert.Contains("ldr x1, [x10]", Text(stub));
        Assert.Contains("mov x2, x12", Text(stub));
    }

    [Fact]
    public void Integer32ArgumentLoadsThroughItsPointer()
    {
        var stub = InvokerStubBuilder.Build(false, [new ScriptArgument(ScriptArgumentKind.Integer32), new ScriptArgument(ScriptArgumentKind.Integer64)]).Value!;
        var text = Text(stub);

        Assert.Equal("ldr x13, [x10]", text[3]);
        Assert.Equal("ldr w0, [x13]", text[4]);
        Assert.Equal("ldr x13, [x10, #8]", text[5]);
        Assert.Equal("ldr x1, [x13]", text[6]);
        Assert.Equal("mov x2, x12", text[7]);
    }

    [Fact]
    public void Vector3ArgumentLoadsThreeFloatLanes()
    {
        var stub = InvokerStubBuilder.Build(true, [new ScriptArgument(ScriptArgumentKind.Float32Struct, 3)]).Value!;
        var text = Text(stub);

        Assert.Contains("ldr s0, [x13]", text);
        Assert.Contains("ldr s1, [x13, #4]", text);
        Assert.Contains("ldr s2, [x13, #8]", text);
        Assert.Contains("mov x1, x12", text);
    }

    [Fact]
    public void Float64ArgumentUsesADoubleRegister()
    {
        var stub = InvokerStubBuilder.Build(false, [new ScriptArgument(ScriptArgumentKind.Float64)]).Value!;

        Assert.Contains("ldr d0, [x13]", Text(stub));
    }

    [Fact]
    public void TooManyIntegerArgumentsAreRefused()
    {
        var arguments = Enumerable.Range(0, 8).Select(_ => new ScriptArgument(ScriptArgumentKind.Integer64)).ToList();

        Assert.False(InvokerStubBuilder.Build(true, arguments).IsOk);
    }

    [Fact]
    public void FloatStructWiderThanFourIsRefused()
    {
        Assert.False(InvokerStubBuilder.Build(true, [new ScriptArgument(ScriptArgumentKind.Float32Struct, 5)]).IsOk);
    }
}
