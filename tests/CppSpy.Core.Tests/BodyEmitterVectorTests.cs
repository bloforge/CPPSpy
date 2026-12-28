using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class BodyEmitterVectorTests
{
    private static readonly TypeRef Float = new() { Code = Et.R4 };
    private static readonly TypeRef Int = new() { Code = Et.I4 };

    private static List<FieldSlot> Fields(params string[] names) =>
        names.Select((name, i) => new FieldSlot { FieldIndex = i, Owner = 0, Name = name, Type = Float, Offset = 4 * i, Size = 4, IsFloat = true }).ToList();

    private static ParamSig[] Parameters(params string[] names) => names.Select(name => new ParamSig(name, Float, false, false)).ToArray();

    [Fact]
    public void FloatFieldsWithMatchingConstructorAreAccepted()
    {
        Assert.True(BodyEmitter.LanesMatchConstructor(Fields("x", "y", "z"), 12, Parameters("x", "y", "z"), 4));
        Assert.True(BodyEmitter.LanesMatchConstructor(Fields("r", "g", "b", "a"), 16, Parameters("r", "g", "b", "a"), 4));
    }

    [Fact]
    public void ConstructorWithOtherParameterOrderIsRefused()
    {
        Assert.False(BodyEmitter.LanesMatchConstructor(Fields("x", "y"), 8, Parameters("y", "x"), 4));
    }

    [Fact]
    public void FewerLanesThanFieldsIsRefused()
    {
        Assert.False(BodyEmitter.LanesMatchConstructor(Fields("x", "y", "z"), 12, Parameters("x", "y", "z"), 2));
    }

    [Fact]
    public void PaddedOrNonFloatFieldsAreRefused()
    {
        Assert.False(BodyEmitter.LanesMatchConstructor(Fields("x", "y"), 16, Parameters("x", "y"), 4));
        var fields = Fields("x", "y");
        fields[1] = new FieldSlot { FieldIndex = 1, Owner = 0, Name = "y", Type = Int, Offset = 4, Size = 4 };
        Assert.False(BodyEmitter.LanesMatchConstructor(fields, 8, Parameters("x", "y"), 4));
    }

    [Fact]
    public void PartialStoreCoversTheLeadingFloatFields()
    {
        Assert.True(BodyEmitter.LanesMatchFields(Fields("x", "y", "z"), 8, 2));
        Assert.True(BodyEmitter.LanesMatchFields(Fields("x", "y", "z"), 12, 4));
    }

    [Fact]
    public void StorePastTheLastFieldIsRefused()
    {
        Assert.False(BodyEmitter.LanesMatchFields(Fields("x", "y", "z"), 16, 4));
        Assert.False(BodyEmitter.LanesMatchFields(Fields("x", "y"), 8, 1));
        Assert.False(BodyEmitter.LanesMatchFields(Fields("x", "y"), 6, 2));
    }

    [Fact]
    public void StoreSpanningTheNextFieldNeedsAFloatAtEveryLane()
    {
        Assert.True(BodyEmitter.LeavesCoverLanes(new List<int> { 0x10, 0x14, 0x18, 0x1C }, 0x10, 16));
        Assert.False(BodyEmitter.LeavesCoverLanes(new List<int> { -1, 0x10, 0x14, 0x18 }, 0x10, 16));
        Assert.False(BodyEmitter.LeavesCoverLanes(new List<int> { 0x10, 0x14, 0x18 }, 0x10, 16));
        Assert.False(BodyEmitter.LeavesCoverLanes(new List<int> { 0x10, 0x14, 0x1C, 0x20 }, 0x10, 16));
    }
}
