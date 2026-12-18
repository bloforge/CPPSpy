using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class AttributeNoiseTests
{
    [Theory]
    [InlineData("[CompilerGenerated]", "Start", true)]
    [InlineData("[CompilerGenerated]", "<Start>b__0", false)]
    [InlineData("[RequiredByNativeCode]", "Update", true)]
    [InlineData("[RequiredByNativeCode(Name = \"x\")]", "<Start>b__0", true)]
    [InlineData("[ReflectedPropertyBag]", "AugmentedObject", true)]
    [InlineData("[SerializeField]", "value", false)]
    [InlineData("[Header(\"Group\")]", "value", false)]
    [InlineData("[DeduplicatedMethod]", "Update", false)]
    public void HidesOnlyNoiseAttributes(string line, string member, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden(line, member));

    [Theory]
    [InlineData("[CompilerGenerated]", "CompilerGenerated")]
    [InlineData("[Header(\"x\")]", "Header")]
    [InlineData("Plain", "Plain")]
    public void ReadsAttributeName(string line, string name) =>
        Assert.Equal(name, AttributeNoise.AttributeName(line));
}
