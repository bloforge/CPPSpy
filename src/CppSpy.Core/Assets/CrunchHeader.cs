using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal readonly record struct CrunchPalette(int Offset, int Size, int Count);

internal sealed record CrunchHeader(
    int Format,
    int Width,
    int Height,
    int Faces,
    CrunchPalette ColorEndpoints,
    CrunchPalette ColorSelectors,
    CrunchPalette AlphaEndpoints,
    CrunchPalette AlphaSelectors,
    int TablesOffset,
    int TablesSize,
    int[] LevelOffsets,
    int DataSize)
{
    private const int MinimumHeaderSize = 74;
    private const int SignatureValue = 0x4878;

    public int LevelEnd(int level) => level + 1 < LevelOffsets.Length ? LevelOffsets[level + 1] : DataSize;

    public static Result<CrunchHeader> Parse(byte[] data)
    {
        if (data.Length < MinimumHeaderSize) return Result<CrunchHeader>.Fail("crunch data is shorter than its header");
        if (BigEndian16(data, 0) != SignatureValue) return Result<CrunchHeader>.Fail("crunch signature is missing");
        int headerSize = BigEndian16(data, 2);
        int dataSize = BigEndian32(data, 6);
        if (headerSize < MinimumHeaderSize || dataSize < headerSize || dataSize > data.Length)
            return Result<CrunchHeader>.Fail("crunch data size is not valid");
        int width = BigEndian16(data, 12);
        int height = BigEndian16(data, 14);
        int levels = data[16];
        int faces = data[17];
        int format = data[18];
        if (width < 1 || height < 1) return Result<CrunchHeader>.Fail("crunch texture size is not valid");
        if (levels < 1 || MinimumHeaderSize + 4 * (levels - 1) > headerSize) return Result<CrunchHeader>.Fail("crunch level count is not valid");
        if (faces != 1) return Result<CrunchHeader>.Fail("cubemap crunch textures cannot be decoded yet");

        var offsets = new int[levels];
        int tablesOffset = 0;
        for (int i = 0; i < levels; i++)
        {
            offsets[i] = BigEndian32(data, 70 + 4 * i);
            if (offsets[i] < headerSize || offsets[i] >= dataSize) return Result<CrunchHeader>.Fail("crunch level offset is not valid");
            if (i > 0 && offsets[i] <= offsets[i - 1]) return Result<CrunchHeader>.Fail("crunch level offsets are not in order");
        }
        var colorEndpoints = Palette(data, 33);
        var colorSelectors = Palette(data, 41);
        var alphaEndpoints = Palette(data, 49);
        var alphaSelectors = Palette(data, 57);
        int tablesSize = BigEndian16(data, 65);
        tablesOffset = BigEndian24(data, 67);
        foreach (var palette in new[] { colorEndpoints, colorSelectors, alphaEndpoints, alphaSelectors })
        {
            if (palette.Count > 0 && (palette.Size < 1 || palette.Offset < headerSize || (long)palette.Offset + palette.Size > dataSize))
                return Result<CrunchHeader>.Fail("crunch palette is outside the file");
        }
        if (tablesSize < 1 || tablesOffset < headerSize || (long)tablesOffset + tablesSize > dataSize)
            return Result<CrunchHeader>.Fail("crunch tables are outside the file");
        return Result<CrunchHeader>.Ok(new CrunchHeader(format, width, height, faces, colorEndpoints, colorSelectors, alphaEndpoints, alphaSelectors, tablesOffset, tablesSize, offsets, dataSize));
    }

    private static CrunchPalette Palette(byte[] data, int at) =>
        new(BigEndian24(data, at), BigEndian24(data, at + 3), BigEndian16(data, at + 6));

    private static int BigEndian16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at, 2));

    private static int BigEndian24(byte[] data, int at) => data[at] << 16 | data[at + 1] << 8 | data[at + 2];

    private static int BigEndian32(byte[] data, int at) => (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at, 4));
}
