namespace CppSpy.Core.Tests;

internal static class ArmWords
{
    public const uint Ret = 0xD65F03C0u;

    public static uint AddLsl4(uint rd, uint rn, uint rm) => 0x8B001000u | rm << 16 | rn << 5 | rd;

    public static uint AddLsl(uint rd, uint rn, uint rm, uint shift) => 0x8B000000u | rm << 16 | shift << 10 | rn << 5 | rd;

    public static uint AddSxtw4(uint rd, uint rn, uint wm) => 0x8B20D000u | wm << 16 | rn << 5 | rd;

    public static uint AddImm(uint rd, uint rn, uint immediate) => 0x91000000u | immediate << 10 | rn << 5 | rd;

    public static uint LdrX(uint rt, uint rn, uint offset) => 0xF9400000u | (offset / 8) << 10 | rn << 5 | rt;

    public static uint Branch(ulong from, ulong to) => 0x14000000u | (uint)((long)(to - from) / 4) & 0x3FFFFFFu;

    public static byte[] Bytes(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4, 4), words[i]);
        return bytes;
    }
}
