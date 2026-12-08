using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public static class TextureEncoder
{
    private const int Rgba32 = 4;
    private const int MaxSide = 8192;
    private const long MaxPixelBytes = 256L << 20;

    private readonly record struct Fields(int Width, int Height, int CompleteSize, int Format, int MipCount, int DataSize);

    public static Result<byte[]> EncodeRgba32(AssetRow row, int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (row.TypeName != "Texture2D") return Result<byte[]>.Fail("object is not a Texture2D");
        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide) return Result<byte[]>.Fail($"texture size {width}x{height} is not valid");
        long pixelBytes = (long)width * height * 4;
        if (pixelBytes > MaxPixelBytes) return Result<byte[]>.Fail("texture is too large to store in the file");
        if (rgba.Length != pixelBytes) return Result<byte[]>.Fail("pixel data does not match the texture size");
        if (TextureReader.ParseVersion(row.Serialized.UnityVersion) is not { } version)
            return Result<byte[]>.Fail($"unity version {row.Serialized.UnityVersion} is not recognised");
        var original = row.Serialized.ObjectBytes(row.Object);
        if (!original.IsOk) return Result<byte[]>.Fail(original.Error!);
        bool big = row.Serialized.BigEndian;
        byte[] source = original.Value!;
        var read = TextureReader.Read(source, row.Serialized.UnityVersion, big);
        if (!read.IsOk) return Result<byte[]>.Fail(read.Error!);
        var fields = Locate(source, version, big);
        if (!fields.IsOk) return Result<byte[]>.Fail(fields.Error!);
        var at = fields.Value!;
        var texture = read.Value!;
        if (ReadInt(source, at.Width, big) != texture.Width || ReadInt(source, at.Height, big) != texture.Height || ReadInt(source, at.Format, big) != texture.Format)
            return Result<byte[]>.Fail("texture layout is not recognised");

        int tail = AtLeast(version, 2020, 1) ? 16 : 12;
        var result = new byte[at.DataSize + 4 + pixelBytes + tail];
        source.AsSpan(0, at.DataSize).CopyTo(result);
        WriteInt(result, at.Width, width, big);
        WriteInt(result, at.Height, height, big);
        WriteInt(result, at.CompleteSize, (int)pixelBytes, big);
        WriteInt(result, at.Format, Rgba32, big);
        WriteInt(result, at.MipCount, 1, big);
        WriteInt(result, at.DataSize, (int)pixelBytes, big);
        CopyBottomUp(rgba, width, height, result.AsSpan(at.DataSize + 4));
        return Result<byte[]>.Ok(result);
    }

    private static Result<Fields> Locate(byte[] source, (int Major, int Minor) version, bool big)
    {
        try
        {
            var cursor = new ByteCursor(source, 0, source.Length, big);
            cursor.ReadLengthPrefixedString();
            if (!AtLeast(version, 2023, 2))
            {
                cursor.ReadInt32();
                cursor.ReadBool();
            }
            if (AtLeast(version, 2020, 2)) cursor.ReadBool();
            cursor.Align4();
            int width = cursor.Position;
            cursor.ReadInt32();
            int height = cursor.Position;
            cursor.ReadInt32();
            int completeSize = cursor.Position;
            cursor.ReadInt32();
            if (AtLeast(version, 2020, 1)) cursor.ReadInt32();
            int format = cursor.Position;
            cursor.ReadInt32();
            int mipCount = cursor.Position;
            cursor.ReadInt32();
            cursor.ReadBool();
            if (AtLeast(version, 2020, 1)) cursor.ReadBool();
            if (AtLeast(version, 2019, 3)) cursor.ReadBool();
            if (AtLeast(version, 2022, 2))
            {
                cursor.Align4();
                cursor.ReadLengthPrefixedString();
            }
            if (AtLeast(version, 2018, 2)) cursor.ReadBool();
            cursor.Align4();
            if (AtLeast(version, 2018, 2)) cursor.ReadInt32();
            cursor.ReadInt32();
            cursor.ReadInt32();
            cursor.Skip(24);
            cursor.ReadInt32();
            cursor.ReadInt32();
            if (AtLeast(version, 2020, 2))
            {
                int blobSize = cursor.ReadInt32();
                cursor.Skip(blobSize);
                cursor.Align4();
            }
            int dataSize = cursor.Position;
            return Result<Fields>.Ok(new Fields(width, height, completeSize, format, mipCount, dataSize));
        }
        catch (AssetFormatException exception)
        {
            return Result<Fields>.Fail(exception.Message);
        }
    }

    private static bool AtLeast((int Major, int Minor) version, int major, int minor) =>
        version.Major > major || (version.Major == major && version.Minor >= minor);

    private static int ReadInt(byte[] bytes, int at, bool big) =>
        big ? BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(at)) : BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at));

    private static void WriteInt(byte[] bytes, int at, int value, bool big)
    {
        if (big) BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(at), value);
        else BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(at), value);
    }

    private static void CopyBottomUp(ReadOnlySpan<byte> rgba, int width, int height, Span<byte> destination)
    {
        int stride = width * 4;
        for (int row = 0; row < height; row++)
            rgba.Slice((height - 1 - row) * stride, stride).CopyTo(destination.Slice(row * stride, stride));
    }
}
