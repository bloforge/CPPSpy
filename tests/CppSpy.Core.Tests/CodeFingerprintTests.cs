using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CodeFingerprintTests
{
    private const uint Ret = 0xD65F03C0;

    private static byte[] Code(params uint[] words)
    {
        var code = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(i * 4), words[i]);
        return code;
    }

    private static ulong Hash(ulong address, string name, params uint[] words) => CodeFingerprint.Compute(Code(words), address, _ => name, (_, _) => name);

    [Fact]
    public void IgnoresMovedCallsToTheSameMethod() => Assert.Equal(Hash(0x1000, "m1", 0x94000400, Ret), Hash(0x9000, "m1", 0x94000777, Ret));

    [Fact]
    public void SeesACallToAnotherMethod() => Assert.NotEqual(Hash(0x1000, "m1", 0x94000400, Ret), Hash(0x1000, "m2", 0x94000400, Ret));

    [Fact]
    public void IgnoresMovedData() => Assert.Equal(Hash(0x1000, "\"hi", 0xD0000008, 0xF9400900, Ret), Hash(0x1000, "\"hi", 0xB0000008, 0xF9400D00, Ret));

    [Fact]
    public void SeesAnotherString() => Assert.NotEqual(Hash(0x1000, "\"hi", 0xD0000008, 0xF9400900, Ret), Hash(0x1000, "\"ho", 0xD0000008, 0xF9400900, Ret));

    [Fact]
    public void SeesAnotherImmediate() => Assert.NotEqual(Hash(0x1000, "", 0x52800020, Ret), Hash(0x1000, "", 0x52800040, Ret));

    [Fact]
    public void SeesAnotherFieldOffsetOnceThePageRegisterIsReloaded() =>
        Assert.NotEqual(Hash(0x1000, "d", 0xD0000008, 0xF9400908, 0xB9401100, Ret), Hash(0x1000, "d", 0xD0000008, 0xF9400908, 0xB9401500, Ret));

    [Fact]
    public void KeepsThePageAfterAStore() =>
        Assert.Equal(Hash(0x1000, "d", 0xD0000008, 0x39000108, 0xF9400900, Ret), Hash(0x1000, "d", 0xD0000008, 0x39000508, 0xF9400D00, Ret));

    [Fact]
    public void DropsThePageOnceTheBaseIsWrittenBack() =>
        Assert.NotEqual(Hash(0x1000, "d", 0xD0000008, 0xF8408509, 0xF9400900, Ret), Hash(0x1000, "d", 0xD0000008, 0xF8408509, 0xF9400D00, Ret));

    [Fact]
    public void KeepsThePageAfterAVectorLiteralLoad() =>
        Assert.Equal(Hash(0x1000, "d", 0xD0000008, 0x9C000048, 0xF9400900, Ret), Hash(0x1000, "d", 0xD0000008, 0x9C000048, 0xF9400D00, Ret));

    [Fact]
    public void KeepsThePageAfterAConditionalBranch() =>
        Assert.Equal(Hash(0x1000, "d", 0xD0000008, 0xB4000048, 0xF9400900, Ret), Hash(0x1000, "d", 0xD0000008, 0xB4000048, 0xF9400D00, Ret));

    [Fact]
    public void DropsThePageAfterAnIndirectCall() =>
        Assert.NotEqual(Hash(0x1000, "d", 0xD0000008, 0xD63F0120, 0xF9400900, Ret), Hash(0x1000, "d", 0xD0000008, 0xD63F0120, 0xF9400D00, Ret));

    [Fact]
    public void KeepsBranchesInsideTheMethod() => Assert.NotEqual(Hash(0x1000, "", 0x14000001, A64.Nop, Ret), Hash(0x1000, "", 0x14000002, A64.Nop, Ret));

    [Theory]
    [InlineData(0x18000040u, 4)]
    [InlineData(0x58000040u, 8)]
    [InlineData(0x98000040u, 4)]
    [InlineData(0x9C000040u, 16)]
    [InlineData(0xD8000040u, 0)]
    public void ReadsTheSizeOfALiteralLoad(uint word, int size)
    {
        var loads = new List<(ulong, int)>();
        CodeFingerprint.Compute(Code(word), 0x1000, _ => "", (address, bytes) => { loads.Add((address, bytes)); return ""; });
        Assert.Equal((0x1008ul, size), Assert.Single(loads));
    }

    [Fact]
    public void ReadsTheAddressAndSizeOfAVectorLoad()
    {
        var loads = new List<(ulong, int)>();
        CodeFingerprint.Compute(Code(0xD0000008, 0x3DC00500), 0x1000, _ => "", (address, size) => { loads.Add((address, size)); return ""; });
        Assert.Equal((0x3010ul, 16), Assert.Single(loads));
    }
}
