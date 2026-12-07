using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ModuleFileNameTests
{
    [Theory]
    [InlineData("Assembly-CSharp.dll", "Assembly-CSharp.dll")]
    [InlineData("UnityEngine.CoreModule.dll", "UnityEngine.CoreModule.dll")]
    [InlineData("Foo.dll.", "Foo.dll")]
    [InlineData(".hidden.dll", ".hidden.dll")]
    public void KeepsSafeNames(string imageName, string expected) =>
        Assert.Equal(expected, ModuleFileName.Pick(imageName, new HashSet<string>()));

    [Theory]
    [InlineData("C:\\Windows\\evil.dll", "C__Windows_evil.dll")]
    [InlineData("..\\..\\evil.dll", ".._.._evil.dll")]
    [InlineData("../evil.dll", ".._evil.dll")]
    [InlineData("sub/Assembly.dll", "sub_Assembly.dll")]
    [InlineData("a|b?c*d\"e<f>g.dll", "a_b_c_d_e_f_g.dll")]
    public void ReplacesSeparatorsAndInvalidCharacters(string imageName, string expected) =>
        Assert.Equal(expected, ModuleFileName.Pick(imageName, new HashSet<string>()));

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("...")]
    [InlineData("")]
    [InlineData("   ")]
    public void DotOnlyOrEmptyNamesUseTheFallback(string imageName) =>
        Assert.Equal("module.dll", ModuleFileName.Pick(imageName, new HashSet<string>()));

    [Theory]
    [InlineData("CON.dll", "_CON.dll")]
    [InlineData("nul.dll", "_nul.dll")]
    [InlineData("COM1.dll", "_COM1.dll")]
    [InlineData("CONSOLE.dll", "CONSOLE.dll")]
    public void PrefixesWindowsDeviceNames(string imageName, string expected) =>
        Assert.Equal(expected, ModuleFileName.Pick(imageName, new HashSet<string>()));

    [Fact]
    public void RepeatedNamesGetASuffixInsteadOfOverwriting()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Assembly-CSharp.dll", ModuleFileName.Pick("Assembly-CSharp.dll", used));
        Assert.Equal("Assembly-CSharp_2.dll", ModuleFileName.Pick("Assembly-CSharp.dll", used));
        Assert.Equal("assembly-csharp_3.dll", ModuleFileName.Pick("assembly-csharp.dll", used));
    }

    [Fact]
    public void TwoNamesThatSanitizeToTheSameFileDoNotCollide()
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Assert.Equal("C__evil.dll", ModuleFileName.Pick("C:\\evil.dll", used));
        Assert.Equal("C__evil_2.dll", ModuleFileName.Pick("C:/evil.dll", used));
    }
}
