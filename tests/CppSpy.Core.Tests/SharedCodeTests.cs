using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class SharedCodeTests
{
    private static readonly TypeRef Object = new() { Code = Et.Object };
    private static readonly TypeRef Int = new() { Code = Et.I4 };
    private static readonly TypeRef FullyShared = new() { Code = Et.ValueType, TypeDef = 3 };

    private static GenericMethodInfo Instance(int method, ulong address, TypeRef[] classArgs, TypeRef[]? methodArgs = null) => new()
    {
        SpecIndex = 0,
        MethodDefIndex = method,
        Address = address,
        ClassArgs = classArgs,
        MethodArgs = methodArgs ?? Array.Empty<TypeRef>(),
    };

    [Fact]
    public void ReferenceSharedInstanceGivesTheCode()
    {
        var shared = Il2CppModel.SharedCode([Instance(5, 0x200, [Int]), Instance(5, 0x100, [Object])]);
        Assert.Equal(0x100UL, shared[5]);
    }

    [Fact]
    public void MethodArgumentsMustBeSharedToo()
    {
        var shared = Il2CppModel.SharedCode([Instance(6, 0x300, [Object], [Int]), Instance(7, 0x400, [], [Object, Object])]);
        Assert.False(shared.ContainsKey(6));
        Assert.Equal(0x400UL, shared[7]);
    }

    [Fact]
    public void ValueAndFullySharedInstancesAreNotUsed()
    {
        var shared = Il2CppModel.SharedCode([Instance(8, 0x500, [Int]), Instance(8, 0x600, [FullyShared]), Instance(9, 0x700, [])]);
        Assert.Empty(shared);
    }
}
