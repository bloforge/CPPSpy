using CppSpy.Core.Naming;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class NativeNamesTests
{
    [Theory]
    [InlineData("sub_12345678")]
    [InlineData("FUN_12345678")]
    [InlineData("nullsub_1")]
    [InlineData("unnamed_function_12345678")]
    public void CSharpFallbackDoesNotExposeGeneratedDisassemblerNames(string generatedName)
    {
        string name = NativeNames.ForCSharp(0x12345678, generatedName);

        Assert.DoesNotContain("sub_", name, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FUN_", name, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("unresolved_native_function_0x", name);
    }

    [Fact]
    public void CSharpNamePrefersARecoveredAliasWhenDisplayNameIsGenerated()
    {
        string name = NativeNames.ForCSharp(
            0x12345678,
            "sub_12345678",
            ["unnamed_function_12345678", "UnityEngine.Transform$$set_position"]);

        Assert.Equal("UnityEngine.Transform$$set_position", name);
    }

    [Fact]
    public void CSharpNamePreservesARealDisplayName()
    {
        string name = NativeNames.ForCSharp(
            0x12345678,
            "UnityEngine.Transform$$set_position",
            ["OtherAlias"]);

        Assert.Equal("UnityEngine.Transform$$set_position", name);
    }
}
