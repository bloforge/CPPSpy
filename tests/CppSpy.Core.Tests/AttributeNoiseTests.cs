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
    [InlineData("[DeduplicatedMethod]", "Update", false)]
    public void HidesOnlyNoiseAttributes(string line, string member, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden(line, new AttributeTarget(member, IsMethod: true)));

    [Theory]
    [InlineData("[SerializeField]", false, false, false)]
    [InlineData("[SerializeField]", true, false, true)]
    [InlineData("[SerializeField]", false, true, true)]
    [InlineData("[Tooltip(\"speed\")]", true, false, false)]
    [InlineData("[Tooltip(\"speed\")]", false, true, true)]
    [InlineData("[Header(\"Group\")]", false, false, false)]
    [InlineData("[Range(0f, 1f)]", false, true, true)]
    [InlineData("[Interface(typeof(IHand))]", false, true, true)]
    [InlineData("[Interface(typeof(IHand))]", true, false, false)]
    [InlineData("[NonSerialized]", false, true, false)]
    public void InspectorAttributesOnStaticOrPublicFieldsAreHidden(string line, bool isPublic, bool isStatic, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden(line, new AttributeTarget("value", IsField: true, IsPublic: isPublic, IsStatic: isStatic)));

    [Theory]
    [InlineData("[SerializeField]", true)]
    [InlineData("[Header(\"Group\")]", true)]
    [InlineData("[Range(0, 1)]", false)]
    [InlineData("[HideInInspector]", false)]
    public void FieldOnlyAttributesOnOtherMembersAreHidden(string line, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden(line, new AttributeTarget("Value")));

    [Theory]
    [InlineData("[CompilerGenerated]", "<>9", true)]
    [InlineData("[SerializeField]", "<>9__17_1", true)]
    [InlineData("[Interface(typeof(IFingerFeatureStateProvider))]", "<>9__17_1", true)]
    [InlineData("[DebuggerHidden]", "<>9__17_1", false)]
    public void InspectorAndGeneratedAttributesInGeneratedTypesAreHidden(string line, string member, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden(line, new AttributeTarget(member, IsField: true, InGeneratedType: true)));

    [Fact]
    public void GeneratedClassKeepsItsOwnCompilerGeneratedAttribute() =>
        Assert.False(AttributeNoise.IsHidden("[CompilerGenerated]", new AttributeTarget("<>c", IsType: true)));

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CreateAssetMenuNeedsAScriptableObject(bool scriptableObject, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden("[CreateAssetMenu(menuName = \"x\")]", new AttributeTarget("Login", IsType: true, IsScriptableObject: scriptableObject)));

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void DefaultMemberIsHiddenOnTypesWithAnIndexer(bool hasIndexer, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden("[DefaultMember(\"Item\")]", new AttributeTarget("FastList", IsType: true, HasIndexer: hasIndexer)));

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    public void ExtensionNeedsAStaticMethodInAStaticClass(bool isStatic, bool staticClass, bool hidden) =>
        Assert.Equal(hidden, AttributeNoise.IsHidden("[Extension]", new AttributeTarget("Run", IsMethod: true, IsStatic: isStatic, InStaticClass: staticClass)));

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void EmptyTrailingArrayIsDroppedOnlyForAnArrayParameter(bool endsWithArray, int count)
    {
        var positional = new List<string> { "typeof(IHand)", CustomAttributeAnalyzer.EmptyArray };
        CustomAttributeAnalyzer.TrimEmptyParams(positional, endsWithArray);
        Assert.Equal(count, positional.Count);
    }

    [Fact]
    public void FilledTrailingArrayIsKept()
    {
        var positional = new List<string> { "typeof(IHand)", "new[] { typeof(IFinger) }" };
        CustomAttributeAnalyzer.TrimEmptyParams(positional, endsWithArray: true);
        Assert.Equal(2, positional.Count);
    }

    [Theory]
    [InlineData("[CompilerGenerated]", "CompilerGenerated")]
    [InlineData("[Header(\"x\")]", "Header")]
    [InlineData("Plain", "Plain")]
    public void ReadsAttributeName(string line, string name) =>
        Assert.Equal(name, AttributeNoise.AttributeName(line));
}
