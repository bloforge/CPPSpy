using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ScriptExporterTests
{
    private static (Il2CppProgram Program, MethodDecompiler Decompiler, int Player) Build()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "health", fixture.Int);
        fixture.Method(fixture.Player, "Tick", fixture.Void);
        var program = fixture.Build();
        return (program, new MethodDecompiler(program), fixture.Player);
    }

    private static string Folder() => Path.Combine(Path.GetTempPath(), "cppspy-export-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Writes_only_the_chosen_language()
    {
        var (program, decompiler, player) = Build();
        string folder = Folder();
        try
        {
            var result = ScriptExporter.ExportScripts(program, decompiler, [player], folder, new ScriptExportOptions(CSharp: true, Cpp: false, IncludeBodies: false, IncludeOffsets: true));

            Assert.True(result.IsOk, result.Error);
            Assert.Equal(1, result.Value!.Count);
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "c#"), "*.cs"));
            Assert.False(Directory.Exists(Path.Combine(folder, "cpp")));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Offsets_are_written_only_when_asked(bool offsets)
    {
        var (program, decompiler, player) = Build();
        string folder = Folder();
        try
        {
            var result = ScriptExporter.ExportScripts(program, decompiler, [player], folder, new ScriptExportOptions(CSharp: true, Cpp: true, IncludeBodies: false, IncludeOffsets: offsets));

            Assert.True(result.IsOk, result.Error);
            string csharp = File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "c#")).Single());
            string cpp = File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "cpp")).Single());
            Assert.Equal(offsets, csharp.Contains("RVA"));
            Assert.Equal(offsets, cpp.Contains("RVA"));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    [Fact]
    public void Refuses_when_no_language_is_chosen()
    {
        var (program, decompiler, player) = Build();

        var result = ScriptExporter.ExportScripts(program, decompiler, [player], Folder(), new ScriptExportOptions(false, false, false, true));

        Assert.False(result.IsOk);
    }
}
