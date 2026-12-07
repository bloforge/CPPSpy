using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class HostileInputTests
{
    private const int Iterations = 1500;

    private static byte[] SyntheticSo(params (int Offset, byte[] Bytes)[] ehFrameRecords)
    {
        var raw = new byte[0x400];
        raw[0] = 0x7F;
        raw[1] = (byte)'E';
        raw[2] = (byte)'L';
        raw[3] = (byte)'F';
        raw[4] = 2;
        raw[5] = 1;
        raw[6] = 1;
        var span = raw.AsSpan();
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x10..], 3);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x12..], 183);
        BinaryPrimitives.WriteUInt32LittleEndian(span[0x14..], 1);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x20..], 64);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x28..], 0x200);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x34..], 64);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x36..], 56);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x38..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x3A..], 64);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x3C..], 3);
        BinaryPrimitives.WriteUInt16LittleEndian(span[0x3E..], 2);

        BinaryPrimitives.WriteUInt32LittleEndian(span[64..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[68..], 5);
        BinaryPrimitives.WriteUInt64LittleEndian(span[72..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(span[80..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(span[88..], 0);
        BinaryPrimitives.WriteUInt64LittleEndian(span[96..], 0x400);
        BinaryPrimitives.WriteUInt64LittleEndian(span[104..], 0x400);
        BinaryPrimitives.WriteUInt64LittleEndian(span[112..], 0x1000);

        WriteSectionHeader(span[0x240..], 1, 1, 2, 0x100, 0x100, 0x80, 8);
        WriteSectionHeader(span[0x280..], 11, 3, 0, 0, 0x300, 21, 1);

        "\0.eh_frame\0.shstrtab\0"u8.CopyTo(span[0x300..]);

        ReadOnlySpan<byte> cie = [0x10, 0, 0, 0, 0, 0, 0, 0, 1, (byte)'z', (byte)'R', 0, 1, 0x78, 30, 1, 0x1B, 0, 0, 0];
        cie.CopyTo(span[0x100..]);
        ReadOnlySpan<byte> fde = [0x10, 0, 0, 0, 0x18, 0, 0, 0, 0xE4, 0x0E, 0, 0, 0x40, 0, 0, 0, 0, 0, 0, 0];
        fde.CopyTo(span[0x114..]);
        foreach (var (offset, bytes) in ehFrameRecords) bytes.CopyTo(raw, offset);
        return raw;
    }

    private static void WriteSectionHeader(Span<byte> header, uint name, uint type, ulong flags, ulong addr, ulong offset, ulong size, ulong alignment)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(header, name);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], type);
        BinaryPrimitives.WriteUInt64LittleEndian(header[8..], flags);
        BinaryPrimitives.WriteUInt64LittleEndian(header[16..], addr);
        BinaryPrimitives.WriteUInt64LittleEndian(header[24..], offset);
        BinaryPrimitives.WriteUInt64LittleEndian(header[32..], size);
        BinaryPrimitives.WriteUInt64LittleEndian(header[48..], alignment);
    }

    private static byte[] Mutate(byte[] seed, Random random)
    {
        var raw = (byte[])seed.Clone();
        switch (random.Next(3))
        {
            case 0:
                for (int i = random.Next(1, 17); i > 0; i--) raw[random.Next(raw.Length)] = (byte)random.Next(256);
                return raw;
            case 1:
                for (int i = random.Next(1, 9); i > 0; i--)
                {
                    int at = random.Next(64, 0x300) & ~7;
                    BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at), random.Next(2) == 0 ? ulong.MaxValue : (ulong)random.NextInt64());
                }
                return raw;
            default:
                return raw[..random.Next(raw.Length + 1)];
        }
    }

    [Fact]
    public void SyntheticElfEhFrameDecodesHandComputedFde()
    {
        var image = ElfLoader.Load(SyntheticSo(), "synthetic.so").Unwrap();
        Assert.Equal(new[] { (0x1000ul, 0x40ul, 0ul) }, EhFrameParser.Parse(image));
    }

    [Fact]
    public void BadEhFrameRecordSkipsOnlyItself()
    {
        var badCie = new byte[28];
        new byte[] { 0x18, 0, 0, 0, 0, 0, 0, 0, 1, (byte)'z', 0 }.CopyTo(badCie, 0);
        Array.Fill(badCie, (byte)0x80, 11, 17);
        byte[] secondFde = [0x10, 0, 0, 0, 0x48, 0, 0, 0, 0xB4, 0x1E, 0, 0, 0x20, 0, 0, 0, 0, 0, 0, 0];
        var raw = SyntheticSo((0x128, badCie), (0x144, secondFde));
        var image = ElfLoader.Load(raw, "synthetic.so").Unwrap();
        Assert.Equal(new[] { (0x1000ul, 0x40ul, 0ul), (0x2000ul, 0x20ul, 0ul) }, EhFrameParser.Parse(image));
    }

    [Fact]
    public void MutatedElfFilesNeverThrowOutOfLoad()
    {
        var seed = SyntheticSo();
        var random = new Random(7);
        for (int i = 0; i < Iterations; i++)
        {
            var loaded = ElfLoader.Load(Mutate(seed, random), "mutated.so");
            if (loaded.IsOk) EhFrameParser.Parse(loaded.Value!);
        }
    }

    [Fact]
    public void MutatedMetadataNeverThrowsOutOfParse()
    {
        var random = new Random(11);
        for (int i = 0; i < Iterations; i++)
        {
            var raw = new byte[random.Next(16, 0x2000)];
            random.NextBytes(raw);
            BinaryPrimitives.WriteUInt32LittleEndian(raw, MetadataParser.Sanity);
            int version = random.Next(24, 41);
            BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(4), version);
            int pairs = version <= 26 ? 32 : 40;
            BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(8), 8 + 8 * pairs);
            for (int table = 0; table < pairs && 16 + 8 * table + 8 <= raw.Length; table++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(16 + 8 * table), random.Next(0, raw.Length));
                BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(20 + 8 * table), random.Next(0, 256));
            }
            MetadataParser.Parse(raw);
        }
    }
}
