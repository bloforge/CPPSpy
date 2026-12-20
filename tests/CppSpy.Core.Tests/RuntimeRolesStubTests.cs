using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class RuntimeRolesStubTests
{
    private const uint Ret = 0xD65F03C0, Nop = 0xD503201F;

    [Fact]
    public void AddSixteenThenReturnIsAValueAddressStub()
    {
        Assert.True(RuntimeRoles.IsValueAddressStub([0x91004000, Ret]));
    }

    [Fact]
    public void AddOtherOffsetIsNotAValueAddressStub()
    {
        Assert.False(RuntimeRoles.IsValueAddressStub([0x91008000, Ret]));
    }

    [Fact]
    public void StubWithoutReturnIsNotAValueAddressStub()
    {
        Assert.False(RuntimeRoles.IsValueAddressStub([0x91004000, Nop]));
    }

    [Fact]
    public void EmptyBodyIsNotAValueAddressStub()
    {
        Assert.False(RuntimeRoles.IsValueAddressStub([]));
    }
}
