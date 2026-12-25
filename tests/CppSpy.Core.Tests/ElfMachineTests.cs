using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class ElfMachineTests
{
    private const ulong Slot = 0x1000, Addend = 0x2000;

    internal static byte[] MakeElf(ushort machine, uint relocationType)
    {
        var raw = new byte[272];
        raw[0] = 0x7F; raw[1] = (byte)'E'; raw[2] = (byte)'L'; raw[3] = (byte)'F';
        raw[4] = 2; raw[5] = 1; raw[6] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(18), machine);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), 64);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(40), 144);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(52), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(54), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(56), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(58), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(60), 2);

        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(64), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(68), 5);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(96), 272);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(104), 272);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(112), 0x1000);

        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(120), Slot);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(128), relocationType);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(136), Addend);

        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(208 + 4), 4);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(208 + 24), 120);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(208 + 32), 24);
        return raw;
    }

    [Fact]
    public void X86_64LibraryLoadsWithItsArch()
    {
        var loaded = ElfLoader.Load(MakeElf(62, 8), "lib.so");
        Assert.True(loaded.IsOk, loaded.Error);
        Assert.Equal("x86_64", loaded.Value!.Arch);
    }

    [Fact]
    public void X86_64RelativeRelocationIsRead()
    {
        var image = ElfLoader.Load(MakeElf(62, 8), "lib.so").Value!;
        Assert.True(image.Relocations.TryGet(Slot, out ulong value));
        Assert.Equal(Addend, value);
    }

    [Fact]
    public void Arm64RelativeRelocationIsReadTheSameWay()
    {
        var image = ElfLoader.Load(MakeElf(183, 1027), "lib.so").Value!;
        Assert.Equal("arm64-v8a", image.Arch);
        Assert.True(image.Relocations.TryGet(Slot, out ulong value));
        Assert.Equal(Addend, value);
    }

    [Fact]
    public void A32BitLibraryPointsToTheArm64One()
    {
        var raw = new byte[64];
        "\u007fELF"u8.CopyTo(raw);
        raw[4] = 1;
        raw[5] = 1;

        Assert.Equal("this is a 32-bit library; open the arm64-v8a one instead", ElfLoader.Load(raw, "lib.so").Error);
    }

    [Fact]
    public void OtherMachinesAreRefused()
    {
        var loaded = ElfLoader.Load(MakeElf(3, 8), "lib.so");
        Assert.False(loaded.IsOk);
        Assert.Contains("e_machine=3", loaded.Error);
    }

    [Fact]
    public void GateRefusesOnlyNonArm64Images()
    {
        var x86 = ElfLoader.Load(MakeElf(62, 8), "lib.so").Value!;
        var arm = ElfLoader.Load(MakeElf(183, 1027), "lib.so").Value!;
        Assert.Null(ArchGate.Refusal(arm, "disassembly"));
        Assert.Equal("disassembly needs arm64-v8a code, and this library is x86_64", ArchGate.Refusal(x86, "disassembly"));
    }

    [Fact]
    public void PatchingIsRefusedForX86()
    {
        var image = ElfLoader.Load(MakeElf(62, 8), "lib.so").Value!;
        var applied = Patcher.Apply(image, 0x100, new byte[] { 0x90 });
        Assert.False(applied.IsOk);
        Assert.Equal("patching needs arm64-v8a code, and this library is x86_64", applied.Error);
        Assert.Empty(image.Patches);
    }
}
