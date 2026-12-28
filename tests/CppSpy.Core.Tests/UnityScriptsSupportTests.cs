using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class UnityScriptsSupportTests
{
    [Fact]
    public void SupportSourceDefinesTheUnsupportedHelper()
    {
        Assert.Empty(CSharpSourceValidator.Validate(UnityScriptsExporter.SupportSource));
        Assert.Contains("static class CppSpy", UnityScriptsExporter.SupportSource, StringComparison.Ordinal);
        Assert.Contains("object Unsupported(string reason)", UnityScriptsExporter.SupportSource, StringComparison.Ordinal);
        Assert.Contains("T Unsupported<T>(string reason)", UnityScriptsExporter.SupportSource, StringComparison.Ordinal);
    }
}
