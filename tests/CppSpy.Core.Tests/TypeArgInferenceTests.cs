using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class TypeArgInferenceTests
{
    [Fact]
    public void InfersWhenEveryTypeArgumentIsMatchedByAnArgument() =>
        Assert.True(TypeArgInference.Infers(1, [(0, true)]));

    [Fact]
    public void InfersSeveralTypeArgumentsFromDifferentParameters() =>
        Assert.True(TypeArgInference.Infers(2, [(-1, false), (1, true), (0, true)]));

    [Fact]
    public void NoTypeArgumentsIsAlwaysInferred() =>
        Assert.True(TypeArgInference.Infers(0, []));

    [Fact]
    public void RejectsTypeArgumentWithoutMatchingParameter() =>
        Assert.False(TypeArgInference.Infers(1, [(-1, true)]));

    [Fact]
    public void RejectsTypeArgumentWhoseArgumentDiffers() =>
        Assert.False(TypeArgInference.Infers(1, [(0, false)]));

    [Fact]
    public void RejectsWhenOneOfTwoTypeArgumentsIsNotCovered() =>
        Assert.False(TypeArgInference.Infers(2, [(0, true), (0, true)]));

    [Fact]
    public void SameTypeComparesKindNameAndDefinition()
    {
        var anchor = new CsType(CsKind.Ref, "Anchor", Ref: new TypeRef { TypeDef = 4 });
        Assert.True(TypeArgInference.SameType(anchor, new CsType(CsKind.Ref, "Anchor", Ref: new TypeRef { TypeDef = 4 })));
        Assert.False(TypeArgInference.SameType(anchor, new CsType(CsKind.Ref, "Anchor", Ref: new TypeRef { TypeDef = 5 })));
        Assert.False(TypeArgInference.SameType(anchor, new CsType(CsKind.Ref, "Other", Ref: new TypeRef { TypeDef = 4 })));
        Assert.False(TypeArgInference.SameType(anchor, CsType.Unknown));
    }
}
