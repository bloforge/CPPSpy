using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

internal static class FixupEncoder
{
    private const long BranchReach = 1L << 27;
    private const long PageReach = 1L << 20;

    public static bool InBranchRange(ulong site, ulong target)
    {
        long delta = unchecked((long)(target - site));
        return delta % 4 == 0 && delta >= -BranchReach && delta < BranchReach;
    }

    public static Result<uint> Encode(uint word, FixupKind kind, ulong site, ulong target) => kind switch
    {
        FixupKind.Call or FixupKind.CallScript or FixupKind.CallOriginal => Branch(word, site, target),
        FixupKind.PageAddress => PageAddress(word, site, target),
        FixupKind.PageOffset => PageOffset(word, target),
        FixupKind.LoadPageOffset => LoadPageOffset(word, target),
        _ => Result<uint>.Fail("unknown fixup kind"),
    };

    private static Result<uint> Branch(uint word, ulong site, ulong target)
    {
        if ((word & 0xFC000000) != 0x94000000) return Result<uint>.Fail("call fixup is not on a bl");
        if (!InBranchRange(site, target)) return Result<uint>.Fail("call target is out of branch range");
        long words = unchecked((long)(target - site)) >> 2;
        return Result<uint>.Ok(0x94000000 | ((uint)words & 0x3FFFFFF));
    }

    private static Result<uint> PageAddress(uint word, ulong site, ulong target)
    {
        if ((word & 0x9F000000) != 0x90000000) return Result<uint>.Fail("page fixup is not on an adrp");
        long pages = unchecked((long)(target >> 12) - (long)(site >> 12));
        if (pages < -PageReach || pages >= PageReach) return Result<uint>.Fail("address is out of adrp range");
        uint immediate = (uint)pages & 0x1FFFFF;
        uint cleared = word & ~((0x3u << 29) | (0x7FFFFu << 5));
        return Result<uint>.Ok(cleared | ((immediate & 3) << 29) | ((immediate >> 2) << 5));
    }

    private static Result<uint> PageOffset(uint word, ulong target)
    {
        if ((word & 0xFFC00000) != 0x91000000) return Result<uint>.Fail("page offset fixup is not on an add immediate");
        return Result<uint>.Ok((word & ~(0xFFFu << 10)) | (((uint)target & 0xFFF) << 10));
    }

    private static Result<uint> LoadPageOffset(uint word, ulong target)
    {
        if ((word & 0xFFC00000) != 0xF9400000) return Result<uint>.Fail("slot fixup is not on a 64-bit ldr");
        uint offset = (uint)target & 0xFFF;
        if (offset % 8 != 0) return Result<uint>.Fail("slot address is not 8-byte aligned");
        return Result<uint>.Ok((word & ~(0xFFFu << 10)) | ((offset / 8) << 10));
    }
}
