using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class UnityConversionsTests
{
    [Fact]
    public void MatchesStaticOneArgumentObjectConversion() =>
        Assert.True(UnityConversions.IsObjectToBoolOrObject("op_Implicit", true, 1, "UnityEngine", "Object"));

    [Theory]
    [InlineData("op_Explicit", true, 1, "UnityEngine", "Object")]
    [InlineData("op_Implicit", false, 1, "UnityEngine", "Object")]
    [InlineData("op_Implicit", true, 2, "UnityEngine", "Object")]
    [InlineData("op_Implicit", true, 1, "UnityEngine", "Vector3")]
    [InlineData("op_Implicit", true, 1, "Game", "Object")]
    public void RejectsOtherConversions(string name, bool isStatic, int argCount, string ns, string type) =>
        Assert.False(UnityConversions.IsObjectToBoolOrObject(name, isStatic, argCount, ns, type));
}
