using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class RuntimeRolesShapeTests
{
    private const uint Ret = 0xD65F03C0, DmbIsh = 0xD5033BBF, Nop = 0xD503201F;
    private const ulong Alloc = 0x10000, Throw = 0x10010;

    private static string? Import(ulong address) => address switch
    {
        Alloc => "__cxa_allocate_exception",
        Throw => "__cxa_throw",
        _ => null,
    };

    private static uint Bl(ulong from, ulong to) => 0x94000000 | (uint)(((long)to - (long)from) >> 2 & 0x3FFFFFF);

    [Fact]
    public void BarrierThenReturnIsAMemoryBarrier()
    {
        Assert.True(RuntimeRoles.IsMemoryBarrier([DmbIsh, Ret]));
        Assert.False(RuntimeRoles.IsMemoryBarrier([Nop, Ret]));
    }

    [Fact]
    public void WrapAndThrowIsAnExceptionRaise()
    {
        ulong at = 0x1000;
        uint[] words = [0xA9BF4FFE, 0xAA0003F3, 0x52800100, Bl(at + 12, Alloc), 0xF9000013, Bl(at + 20, Throw)];
        Assert.True(RuntimeRoles.IsExceptionRaise(words, at, Import));
    }

    [Fact]
    public void RaiseThatOverwritesTheSavedRegisterIsRefused()
    {
        ulong at = 0x1000;
        uint[] words = [0xAA0003F3, 0xD2800013, 0x52800100, Bl(at + 12, Alloc), 0xF9000013, Bl(at + 20, Throw)];
        Assert.False(RuntimeRoles.IsExceptionRaise(words, at, Import));
    }

    [Fact]
    public void RaiseWithoutTheStoredExceptionIsRefused()
    {
        ulong at = 0x1000;
        uint[] words = [0xAA0003F3, 0x52800100, Bl(at + 8, Alloc), Bl(at + 12, Throw)];
        Assert.False(RuntimeRoles.IsExceptionRaise(words, at, Import));
    }

    [Fact]
    public void StubThatClearsFieldsThenCallsIsARaiseStub()
    {
        ulong at = 0x2000;
        Assert.Equal(0x3000UL, RuntimeRoles.RaiseStubTarget([0xF81F0FFE, 0xA9037C1F, Bl(at + 8, 0x3000)], at));
        Assert.Null(RuntimeRoles.RaiseStubTarget([0xF81F0FFE, 0xAA0003F3, Bl(at + 8, 0x3000)], at));
    }
}
