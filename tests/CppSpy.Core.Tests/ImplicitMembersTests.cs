using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ImplicitMembersTests
{
    [Theory]
    [InlineData(0, 6, false, 1, true)]
    [InlineData(1, 6, false, 1, false)]
    [InlineData(0, 6, false, 2, false)]
    [InlineData(0, 1, false, 1, false)]
    [InlineData(0, 4, true, 1, true)]
    [InlineData(0, 4, false, 1, false)]
    public void DefaultConstructorIsTheOnlyPublicParameterlessOne(int parameters, int access, bool abstractType, int constructors, bool expected) =>
        Assert.Equal(expected, ImplicitMembers.IsDefaultConstructorShape(parameters, access, abstractType, constructors));

    [Theory]
    [InlineData("{\n}\n", true)]
    [InlineData("{\n    // empty\n}\n", false)]
    [InlineData("{\n    x = 1;\n}\n", false)]
    public void EmptyBodyIsOnlyBraces(string body, bool expected) =>
        Assert.Equal(expected, ImplicitMembers.IsEmptyBody(body));
}
