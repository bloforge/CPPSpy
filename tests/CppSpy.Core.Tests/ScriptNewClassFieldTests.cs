using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class ScriptNewClassFieldTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    [Fact]
    public void FieldsOfANewClassGetOffsetsAfterTheObjectHeader()
    {
        var script = Bind("namespace Mods; public class Helper { public int speed; public byte flag; public long big; }", new BindingFixture());

        var fields = Assert.Single(script.Classes).Fields;
        Assert.Equal(new[] { 0x10, 0x14, 0x18 }, fields.Select(field => field.Offset));
    }

    [Fact]
    public void FieldsOfANewClassAreBoundWithTheirOffsets()
    {
        var script = Bind("namespace Mods; public class Helper { public int speed; }", new BindingFixture());

        Assert.Empty(script.Diagnostics);
        Assert.Equal(0x10, Assert.Single(script.Classes).Fields[0].Offset);
    }

    [Fact]
    public void AFieldOfAnUnknownTypeIsReported()
    {
        var script = Bind("namespace Mods; public class Helper { public Missing value; }", new BindingFixture());

        Assert.Contains(script.Diagnostics, diagnostic => diagnostic.Code == "CS0246");
    }

    [Fact]
    public void AMethodOfANewClassThatWritesItsFieldCompiles()
    {
        var fixture = new BindingFixture();
        var program = fixture.Build();
        string source = "namespace Mods; public class Helper { public int speed; public void Tick() { speed = 3; } }";

        var compiled = ScriptCompiler.Compile(program, program.Image, source, new ScriptCompileOptions { Emit = new EmitOptions { NullChecks = false } });

        Assert.True(compiled.IsOk, compiled.Error);
        Assert.False(compiled.Value!.HasErrors, string.Join("; ", compiled.Value.Diagnostics.Select(d => d.Message)));
        Assert.Single(compiled.Value.Methods);
    }

    [Fact]
    public void TheCompiledScriptKeepsTheBoundClassAndItsMethodSignatures()
    {
        var fixture = new BindingFixture();
        var program = fixture.Build();
        string source = "namespace Mods; public class Helper { public int speed; public int Read(int bonus) { return speed + bonus; } }";

        var compiled = ScriptCompiler.Compile(program, program.Image, source, new ScriptCompileOptions { Emit = new EmitOptions { NullChecks = false } }).Value!;

        var cls = Assert.Single(compiled.Classes);
        Assert.Equal("Helper", cls.Name);
        Assert.Equal(compiled.Methods.Count, compiled.BoundMethods.Count);
        var method = Assert.Single(compiled.BoundMethods);
        Assert.Equal("Read", method.Name);
        Assert.Equal(CsTypeKind.Int, method.ReturnType.Kind);
        Assert.Equal(CsTypeKind.Int, Assert.Single(method.Parameters).Type.Kind);
    }
}
