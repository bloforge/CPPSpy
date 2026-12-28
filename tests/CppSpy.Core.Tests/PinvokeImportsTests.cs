using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class PinvokeImportsTests
{
    private static readonly Dictionary<ulong, string> Strings = new() { [0x5010] = "libfoo", [0x5020] = "foo_init" };

    private static uint Adrp(int rd, int pages) => 0x90000000u | (uint)((pages & 3) << 29) | (uint)(((pages >> 2) & 0x7FFFF) << 5) | (uint)rd;
    private static uint Add(int rd, int rn, int imm) => 0x91000000u | (uint)(imm << 10) | (uint)(rn << 5) | (uint)rd;
    private static uint Movz(int rd, int imm) => 0xD2800000u | (uint)(imm << 5) | (uint)rd;
    private static uint Str(int rt, int offset) => 0xF9000000u | (uint)((offset / 8) << 10) | (31u << 5) | (uint)rt;
    private static uint Stp(int rt, int rt2, int offset) => 0xA9000000u | (uint)(((offset / 8) & 0x7F) << 15) | (uint)(rt2 << 10) | (31u << 5) | (uint)rt;
    private const uint Bl = 0x94000000u;

    private static (string Module, string EntryPoint)? Find(params uint[] words) => PinvokeImports.Find(words, 0x1000, address => Strings.GetValueOrDefault(address));

    [Fact]
    public void ReadsModuleAndEntryPointFromArguments()
    {
        var import = Find(Adrp(8, 4), Add(8, 8, 0x10), Movz(9, 6), Stp(8, 9, 0x10), Adrp(10, 4), Add(10, 10, 0x20), Movz(11, 8), Str(10, 0x20), Str(11, 0x28), Bl);
        Assert.Equal(("libfoo", "foo_init"), import);
    }

    [Fact]
    public void RefusesLengthThatDoesNotMatch()
    {
        Assert.Null(Find(Adrp(8, 4), Add(8, 8, 0x10), Movz(9, 5), Stp(8, 9, 0x10), Adrp(10, 4), Add(10, 10, 0x20), Movz(11, 8), Str(10, 0x20), Str(11, 0x28), Bl));
    }

    [Fact]
    public void IgnoresStoresAfterTheCall()
    {
        Assert.Null(Find(Adrp(8, 4), Add(8, 8, 0x10), Movz(9, 6), Stp(8, 9, 0x10), Bl, Adrp(10, 4), Add(10, 10, 0x20), Movz(11, 8), Str(10, 0x20), Str(11, 0x28)));
    }
}
