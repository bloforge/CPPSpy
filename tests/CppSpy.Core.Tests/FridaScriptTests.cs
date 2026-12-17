using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class FridaScriptTests
{
    private static string Sample() => FridaScript.Build("libil2cpp.so", new List<(string, string, IReadOnlyList<(ulong, byte[])>)>
    {
        ("get_IsVip", "method", new List<(ulong, byte[])> { (0x1A2B0, new byte[] { 0x20, 0x00, 0x80, 0x52 }) }),
        ("say \"hi\"", "calls", new List<(ulong, byte[])> { (0x10, new byte[] { 0x1F, 0x20, 0x03, 0xD5 }), (0x20, new byte[] { 0x1F, 0x20, 0x03, 0xD5 }) }),
    });

    [Fact]
    public void NamesTheModule() => Assert.Contains("const moduleName = \"libil2cpp.so\";", Sample());

    [Fact]
    public void WritesEachPatchAsRvaAndBytes()
    {
        string script = Sample();
        Assert.Contains("[0x1A2B0, [0x20, 0x00, 0x80, 0x52]]", script);
        Assert.Contains("[0x10, [0x1F, 0x20, 0x03, 0xD5]], [0x20, [0x1F, 0x20, 0x03, 0xD5]]", script);
    }

    [Fact]
    public void EscapesNames() => Assert.Contains("name: \"say \\u0022hi\\u0022\"", Sample());

    [Fact]
    public void NamesEachSkippedHookWithItsReason()
    {
        string script = FridaScript.Build("libil2cpp.so", new List<(string, string, IReadOnlyList<(ulong, byte[])>)>(),
            new List<(string Name, string Reason)> { ("Greeting", "string literal, changed in global-metadata.dat") });

        Assert.Contains("{ name: \"Greeting\", reason: \"string literal, changed in global-metadata.dat\" }", script);
        Assert.Contains("[cppspy] not applied: ", script);
    }

    [Fact]
    public void PatchesThroughPatchCodeAndWaitsForTheModule()
    {
        string script = Sample();
        Assert.Contains("Memory.patchCode(module.base.add(rva)", script);
        Assert.Contains("Process.findModuleByName(moduleName)", script);
        Assert.Contains("setInterval", script);
        Assert.DoesNotContain("\r", script);
    }
}
