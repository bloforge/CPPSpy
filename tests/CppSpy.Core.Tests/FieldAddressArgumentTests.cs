using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldAddressArgumentTests
{
    private static CsType Struct(int typeDef) => new(CsKind.Struct, "Vector3", 96, true, new TypeRef { Code = Et.ValueType, TypeDef = typeDef });

    [Fact]
    public void SamePrimitiveMatches() => Assert.True(Il2CppLowering.SameStorage(CsType.Bool, CsType.Bool));

    [Fact]
    public void DifferentPrimitiveDoesNotMatch() => Assert.False(Il2CppLowering.SameStorage(CsType.Int32, CsType.Single));

    [Fact]
    public void SameSizeDifferentNameDoesNotMatch() => Assert.False(Il2CppLowering.SameStorage(CsType.Int64, CsType.IntPtr));

    [Fact]
    public void SameStructMatches() => Assert.True(Il2CppLowering.SameStorage(Struct(4), Struct(4)));

    [Fact]
    public void OtherStructDoesNotMatch() => Assert.False(Il2CppLowering.SameStorage(Struct(4), Struct(5)));

    [Fact]
    public void StructDoesNotMatchPrimitive() => Assert.False(Il2CppLowering.SameStorage(Struct(4), CsType.Single));

    [Fact]
    public void UnknownDoesNotMatch() => Assert.False(Il2CppLowering.SameStorage(CsType.Unknown, CsType.Unknown));

    [Fact]
    public void StringMatchesString()
    {
        var text = new CsType(CsKind.Ref, "string", 64, false, new TypeRef { Code = Et.String, TypeDef = -1 });

        Assert.True(Il2CppLowering.SameStorage(text, text));
    }

    [Fact]
    public void StringDoesNotMatchObject()
    {
        var text = new CsType(CsKind.Ref, "string", 64, false, new TypeRef { Code = Et.String, TypeDef = -1 });
        var any = new CsType(CsKind.Ref, "object", 64, false, new TypeRef { Code = Et.Object, TypeDef = -1 });

        Assert.False(Il2CppLowering.SameStorage(text, any));
    }
}
