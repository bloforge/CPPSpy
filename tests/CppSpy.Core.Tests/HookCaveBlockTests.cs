using System.Buffers.Binary;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class HookCaveBlockTests
{
    private const uint Pattern = 0x12345678;

    private static BinaryImage Image() => new()
    {
        Path = "libil2cpp.so",
        Sections = Array.Empty<Section>(),
        Segments = new[] { new Segment("LOAD", 0x1000, 0, 0x200, 0x200, "RX") },
        Imports = Array.Empty<Symbol>(),
        Exports = Array.Empty<Symbol>(),
        Raw = new byte[0x200],
    };

    private static byte[] Library()
    {
        var raw = new byte[0x200];
        raw[0] = 0x7F;
        raw[1] = (byte)'E';
        raw[2] = (byte)'L';
        raw[3] = (byte)'F';
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(0x20), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(0x36), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(0x38), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(64), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(68), 5);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(80), 0x1000);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(88), 0x1000);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(96), 0x200);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(104), 0x200);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(112), 0x1000);
        return raw;
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(1, 16, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(3, 1, 0)]
    public void FreeSlotSkipsTheTakenRange(int start, int count, int expected) =>
        Assert.Equal(expected, HookCave.FreeSlot([(start, count)], 1));

    [Fact]
    public void FreeSlotFindsARunLongEnoughForABlock()
    {
        Assert.Equal(0, HookCave.FreeSlot(Array.Empty<(int Start, int Count)>(), 16));
        Assert.Equal(17, HookCave.FreeSlot([(0, 1), (1, 16)], 16));
        Assert.Equal(1, HookCave.FreeSlot([(0, 1), (17, 16)], 16));
        Assert.Equal(1, HookCave.FreeSlot([(0, 1), (2, 1), (4, 1)], 1));
    }

    [Fact]
    public void FreeSlotIgnoresRangesGivenOutOfOrder() =>
        Assert.Equal(2, HookCave.FreeSlot([(3, 4), (0, 1), (1, 1)], 1));

    [Fact]
    public void BlockIsWrittenAtItsSlotInsideTheNewSegment()
    {
        var block = new byte[HookCave.SlotSize * 16];
        BinaryPrimitives.WriteUInt32LittleEndian(block, Pattern);
        var extended = HookCave.Extend(Image(), Library(), Array.Empty<CustomHook>(), [(2, block)]);
        Assert.True(extended.IsOk, extended.Error);
        var output = extended.Value!;
        ulong size = 0x1000 + 18 * HookCave.SlotSize;
        Assert.Equal(0x10000 + size, (ulong)output.Length);
        Assert.Equal(Pattern, BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan((int)(0x10000 + 0x1000 + 2 * HookCave.SlotSize))));
        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(0x38)));
    }

    [Fact]
    public void BlocksOnlyLibraryKeepsItsOriginalSegmentsAndAddsTheNewOne()
    {
        var raw = Library();
        var extended = HookCave.Extend(Image(), raw, Array.Empty<CustomHook>(), [(0, new byte[HookCave.SlotSize * 16])]);
        Assert.True(extended.IsOk, extended.Error);
        Assert.Equal(0x10000 + 0x1000 + 16 * HookCave.SlotSize, (ulong)extended.Value!.Length);
        Assert.Equal(raw[0x100..0x200], extended.Value[0x100..0x200]);
    }

    [Fact]
    public void NothingToAddLeavesTheLibraryAlone()
    {
        var raw = Library();
        var extended = HookCave.Extend(Image(), raw, Array.Empty<CustomHook>(), Array.Empty<(int Slot, byte[] Code)>());
        Assert.True(extended.IsOk, extended.Error);
        Assert.Same(raw, extended.Value);
    }
}
