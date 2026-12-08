namespace CppSpy.Core.Assets;

internal static class TextureReader
{
    internal const int MaxSide = 16384;

    public static Result<TextureInfo> Read(byte[] bytes, string unityVersion, bool bigEndian)
    {
        if (ParseVersion(unityVersion) is not { } version)
            return Result<TextureInfo>.Fail($"unity version {unityVersion} is not recognised");
        if (!AtLeast(version, 2017, 3))
            return Result<TextureInfo>.Fail($"textures from unity {unityVersion} are not supported");
        try
        {
            return Result<TextureInfo>.Ok(ReadFields(new ByteCursor(bytes, 0, bytes.Length, bigEndian), version));
        }
        catch (AssetFormatException exception)
        {
            return Result<TextureInfo>.Fail(exception.Message);
        }
    }

    internal static (int Major, int Minor)? ParseVersion(string text)
    {
        var parts = text.Split('.');
        if (parts.Length < 2) return null;
        if (!int.TryParse(parts[0], out int major) || !int.TryParse(TakeDigits(parts[1]), out int minor)) return null;
        return (major, minor);
    }

    private static bool AtLeast((int Major, int Minor) version, int major, int minor) =>
        version.Major > major || (version.Major == major && version.Minor >= minor);

    private static string TakeDigits(string text)
    {
        int end = 0;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
        return text[..end];
    }

    private static TextureInfo ReadFields(ByteCursor cursor, (int Major, int Minor) version)
    {
        string name = cursor.ReadLengthPrefixedString();
        if (!AtLeast(version, 2023, 2))
        {
            cursor.ReadInt32();
            cursor.ReadBool();
        }
        if (AtLeast(version, 2020, 2)) cursor.ReadBool();
        cursor.Align4();

        int width = cursor.ReadInt32();
        int height = cursor.ReadInt32();
        cursor.ReadInt32();
        if (AtLeast(version, 2020, 1)) cursor.ReadInt32();
        int format = cursor.ReadInt32();
        int mipCount = cursor.ReadInt32();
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
        int imageCount = cursor.ReadInt32();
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

        if (width is < 1 or > MaxSide || height is < 1 or > MaxSide)
            throw new AssetFormatException($"texture size {width}x{height} is not valid");
        if (mipCount < 0) throw new AssetFormatException("texture mip count is negative");

        int dataSize = cursor.ReadInt32();
        if (dataSize < 0) throw new AssetFormatException("texture data size is negative");
        if (dataSize > 0)
        {
            cursor.Need(dataSize);
            return new TextureInfo(name, width, height, format, mipCount, imageCount, dataSize, cursor.Position, string.Empty, 0, 0);
        }

        long streamOffset = AtLeast(version, 2020, 1) ? cursor.ReadInt64() : cursor.ReadUInt32();
        uint streamSize = cursor.ReadUInt32();
        string streamPath = cursor.ReadLengthPrefixedString();
        if (streamOffset < 0) throw new AssetFormatException("texture stream offset is not valid");
        if (streamPath.Length == 0) throw new AssetFormatException("texture has no pixel data");
        return new TextureInfo(name, width, height, format, mipCount, imageCount, 0, 0, streamPath, streamOffset, streamSize);
    }
}
