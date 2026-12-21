using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptClassBuilderTests
{
    private const string Source = "namespace Mods; public class Helper { public int speed; public void Tick(int bonus) { speed = bonus; } public int Read() { return speed; } }";

    private static (BindingFixture Fixture, CompiledScript Script) Compiled()
    {
        var fixture = new BindingFixture();
        var program = fixture.Build();
        var script = ScriptCompiler.Compile(program, program.Image, Source, new ScriptCompileOptions { Emit = new EmitOptions { NullChecks = false } }).Value!;
        return (fixture, script);
    }

    [Fact]
    public void TheDescriptionHasTheFieldsAtTheirOffsetsAndTheObjectAsParent()
    {
        var (fixture, script) = Compiled();
        var program = fixture.Build();

        var described = ScriptClassBuilder.Describe(script, script.Classes[0], new ScriptSymbols(program), new ScriptTypeIndexes(program), new Dictionary<string, int>(), new ulong[] { 0x7000, 0x7100 }, ScriptNewClass.ImageName);

        Assert.True(described.IsOk, described.Error);
        var cls = described.Value!;
        Assert.Equal("Helper", cls.Name);
        Assert.Equal("Mods", cls.Namespace);
        Assert.Equal(fixture.SystemObject, cls.ParentTypeIndex);
        Assert.Equal(0x14u, cls.InstanceSize);
        var field = Assert.Single(cls.Fields);
        Assert.Equal("speed", field.Name);
        Assert.Equal(0x10, field.Offset);
        Assert.Equal(fixture.Int, field.TypeIndex);
    }

    [Fact]
    public void EachMethodHasItsSignatureAndCodeAddress()
    {
        var (fixture, script) = Compiled();
        var program = fixture.Build();

        var cls = ScriptClassBuilder.Describe(script, script.Classes[0], new ScriptSymbols(program), new ScriptTypeIndexes(program), new Dictionary<string, int>(), new ulong[] { 0x7000, 0x7100 }, ScriptNewClass.ImageName).Value!;

        Assert.Equal(2, cls.Methods.Count);
        var tick = cls.Methods.Single(method => method.Name == "Tick");
        Assert.Equal(fixture.Void, tick.ReturnTypeIndex);
        Assert.Equal(0x0006, tick.Flags);
        Assert.Equal(0x7000UL, tick.Code);
        Assert.Equal(new[] { "bonus" }, tick.Parameters.Select(parameter => parameter.Name));
        Assert.Equal(fixture.Int, tick.Parameters[0].TypeIndex);
        var read = cls.Methods.Single(method => method.Name == "Read");
        Assert.Equal(fixture.Int, read.ReturnTypeIndex);
        Assert.Equal(0x7100UL, read.Code);
    }

    [Fact]
    public void AClassBasedOnANewClassIsRefused()
    {
        var fixture = new BindingFixture();
        var program = fixture.Build();
        var compiled = ScriptCompiler.Compile(program, program.Image, "namespace Mods; public class A { } public class B : A { public void Tick() { } }", new ScriptCompileOptions { Emit = new EmitOptions { NullChecks = false } }).Value!;

        var described = ScriptClassBuilder.Describe(compiled, compiled.Classes[1], new ScriptSymbols(program), new ScriptTypeIndexes(program), new Dictionary<string, int>(), new ulong[] { 0x7000 }, ScriptNewClass.ImageName);

        Assert.False(described.IsOk);
    }

    [Fact]
    public void ARefParameterUsesTheByRefEntryOfItsType()
    {
        var fixture = new BindingFixture();
        int byRefInt = fixture.Typed(fixture.Int, 1u << 29);
        var program = fixture.Build();
        var compiled = ScriptCompiler.Compile(program, program.Image, "namespace Mods; public class Helper { public void Set(ref int value) { value = 1; } }", new ScriptCompileOptions { Emit = new EmitOptions { NullChecks = false } }).Value!;
        Assert.False(compiled.HasErrors, string.Join("; ", compiled.Diagnostics.Select(diagnostic => diagnostic.Message)));

        var cls = ScriptClassBuilder.Describe(compiled, compiled.Classes[0], new ScriptSymbols(program), new ScriptTypeIndexes(program), new Dictionary<string, int>(), new ulong[] { 0x7000 }, ScriptNewClass.ImageName);

        Assert.True(cls.IsOk, cls.Error);
        var set = Assert.Single(cls.Value!.Methods);
        var parameter = Assert.Single(set.Parameters);
        Assert.Equal(byRefInt, parameter.TypeIndex);
    }

    [Fact]
    public void ARefParameterWithNoByRefEntryIsRefused()
    {
        var fixture = new BindingFixture();
        var program = fixture.Build();
        var compiled = ScriptCompiler.Compile(program, program.Image, "namespace Mods; public class Helper { public void Set(ref int value) { value = 1; } }", new ScriptCompileOptions { Emit = new EmitOptions { NullChecks = false } }).Value!;

        var cls = ScriptClassBuilder.Describe(compiled, compiled.Classes[0], new ScriptSymbols(program), new ScriptTypeIndexes(program), new Dictionary<string, int>(), new ulong[] { 0x7000 }, ScriptNewClass.ImageName);

        Assert.False(cls.IsOk);
        Assert.Contains("Set: int has no byref il2cpp type in this build", cls.Error);
    }
}
