using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class HeaderExporterTests
{
    [Theory]
    [InlineData("register", "register_")]
    [InlineData("union", "union_")]
    [InlineData("signed", "signed_")]
    [InlineData("health", "health")]
    [InlineData("<x>k__BackingField", "_x_k__BackingField")]
    public void RenamesFieldsThatAreCKeywords(string raw, string expected) => Assert.Equal(expected, HeaderExporter.FieldIdent(raw));
}
