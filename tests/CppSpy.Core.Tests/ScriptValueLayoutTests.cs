using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Tests;

public class ScriptValueLayoutTests
{
    [Fact]
    public void ThreeFloatsAreAHomogeneousAggregateOfFourByteMembers()
    {
        Assert.Equal((3, 4), HomogeneousAggregate.Shape([Et.R4, Et.R4, Et.R4]));
    }

    [Fact]
    public void FourDoublesAreAHomogeneousAggregateOfEightByteMembers()
    {
        Assert.Equal((4, 8), HomogeneousAggregate.Shape([Et.R8, Et.R8, Et.R8, Et.R8]));
    }

    [Fact]
    public void OneDoubleIsAHomogeneousAggregateOfOneMember()
    {
        Assert.Equal((1, 8), HomogeneousAggregate.Shape([Et.R8]));
    }

    [Fact]
    public void FiveFloatsAreNotAHomogeneousAggregate()
    {
        Assert.Equal((0, 0), HomogeneousAggregate.Shape([Et.R4, Et.R4, Et.R4, Et.R4, Et.R4]));
    }

    [Fact]
    public void MixedFloatAndDoubleMembersAreNotAHomogeneousAggregate()
    {
        Assert.Equal((0, 0), HomogeneousAggregate.Shape([Et.R4, Et.R8]));
    }

    [Fact]
    public void IntegerMembersAreNotAHomogeneousAggregate()
    {
        Assert.Equal((0, 0), HomogeneousAggregate.Shape([Et.I4, Et.I4]));
    }

    [Fact]
    public void AStructWithAReferenceMemberIsNotAHomogeneousAggregate()
    {
        Assert.Equal((0, 0), HomogeneousAggregate.Shape([Et.R4, Et.Class]));
    }

    [Fact]
    public void AnEmptyStructIsNotAHomogeneousAggregate()
    {
        Assert.Equal((0, 0), HomogeneousAggregate.Shape([]));
    }

    [Fact]
    public void APrimitiveDoubleHasNoAggregateShape()
    {
        var layout = new ScriptRuntimeFixture().Build().Runtime().ValueTypeLayout(new TypeRef { Code = Et.R8 }).Value!;
        Assert.Equal((8, 8, 0, 0), (layout.Size, layout.Alignment, layout.HomogeneousCount, layout.HomogeneousSize));
    }
}
