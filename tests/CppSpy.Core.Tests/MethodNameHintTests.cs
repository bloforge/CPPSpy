using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public sealed class MethodNameHintTests
{
    [Fact]
    public void OperatorMethodsGiveNoHintSoTheTypeNameIsUsed()
    {
        Assert.Null(BodyEmitter.MethodNameHint("op_Multiply"));
        Assert.Null(BodyEmitter.MethodNameHint("op_Implicit"));
        Assert.Null(BodyEmitter.MethodNameHint("op_Equality"));
    }

    [Fact]
    public void ConstructorsGiveNoHint()
    {
        Assert.Null(BodyEmitter.MethodNameHint(".ctor"));
        Assert.Null(BodyEmitter.MethodNameHint(".cctor"));
    }

    [Fact]
    public void InternalWrapperPrefixIsRemoved()
    {
        Assert.Equal("fromEulerRad", BodyEmitter.MethodNameHint("Internal_FromEulerRad"));
    }

    [Fact]
    public void AccessorAndVerbPrefixesAreRemoved()
    {
        Assert.Equal("transform", BodyEmitter.MethodNameHint("get_transform"));
        Assert.Equal("playerName", BodyEmitter.MethodNameHint("GetPlayerName"));
        Assert.Equal("objectsOfType", BodyEmitter.MethodNameHint("FindObjectsOfType"));
    }
}
