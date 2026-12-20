using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ExtensionMethodsTests
{
    [Theory]
    [InlineData("[Extension]")]
    [InlineData("[ExtensionAttribute]")]
    [InlineData("[System.Runtime.CompilerServices.ExtensionAttribute]")]
    public void RecognizesExtensionAttribute(string attributeLine) =>
        Assert.True(ExtensionMethods.IsExtensionAttribute(attributeLine));

    [Theory]
    [InlineData("[Serializable]")]
    [InlineData("[ExtensionFoo]")]
    [InlineData("[System.Runtime.CompilerServices.CompilerGeneratedAttribute]")]
    public void IgnoresOtherAttributes(string attributeLine) =>
        Assert.False(ExtensionMethods.IsExtensionAttribute(attributeLine));

    [Fact]
    public void FindsExtensionAmongSeveralAttributes() =>
        Assert.True(ExtensionMethods.HasAttribute(["[Serializable]", "[Extension]"]));

    [Fact]
    public void NoAttributesIsNotAnExtension() =>
        Assert.False(ExtensionMethods.HasAttribute([]));
}
