using System.IO;

namespace CppSpy.Core.Assets;

public static class ThumbnailDecoder
{
    public static Result<ThumbnailImage> Make(AssetRow row, AssetCatalog catalog, int side)
    {
        try
        {
            return row.TypeName switch
            {
                "Texture2D" or "Cubemap" => FromTexture(row, catalog.Streams, side),
                "Sprite" => FromSprite(row, catalog, side),
                _ when TextureImage.CanDecode(row.TypeName) => WholeTexture(row, catalog.Streams, side),
                _ => Result<ThumbnailImage>.Fail($"{row.TypeName} has no preview"),
            };
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            return Result<ThumbnailImage>.Fail($"preview failed: {exception.Message}");
        }
    }

    internal static bool IsExpected(Exception exception) =>
        exception is AssetFormatException or ArgumentException or IndexOutOfRangeException or InvalidDataException
            or OverflowException or InvalidOperationException or IOException or UnauthorizedAccessException;

    private static Result<ThumbnailImage> FromSprite(AssetRow row, AssetCatalog catalog, int side)
    {
        var decoded = SpriteImage.Decode(catalog, row);
        if (!decoded.IsOk) return Result<ThumbnailImage>.Fail(decoded.Error!);
        var image = decoded.Value!;
        return Result<ThumbnailImage>.Ok(new ThumbnailImage(TextureThumbnail.Fit(image, side), image.Width, image.Height, "sprite"));
    }

    private static Result<ThumbnailImage> FromTexture(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams, int side)
    {
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<ThumbnailImage>.Fail(bytes.Error!);
        var read = TextureReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
        if (!read.IsOk) return Result<ThumbnailImage>.Fail(read.Error!);
        var info = read.Value!;
        int level = TextureMips.LevelFor(info.Width, info.Height, info.MipCount, side);
        if (!TextureMips.TryRange(info.Format, info.Width, info.Height, level, out long offset, out long size) || size > int.MaxValue)
            return WholeTexture(row, streams, side);
        long available = info.IsStreamed ? info.StreamSize : info.DataSize;
        if (offset + size > available) return Result<ThumbnailImage>.Fail("texture data is shorter than its header says");
        var data = info.IsStreamed ? ReadStream(info, streams, offset, size) : ReadObject(info, bytes.Value!, offset, size);
        if (!data.IsOk) return Result<ThumbnailImage>.Fail(data.Error!);
        int width = TextureMips.MipWidth(info.Width, level);
        int height = TextureMips.MipWidth(info.Height, level);
        var mip = info with { Width = width, Height = height, DataOffset = 0, DataSize = (int)size };
        var rgba = TextureDecoder.ToRgba(mip, data.Value!);
        if (!rgba.IsOk) return Result<ThumbnailImage>.Fail(rgba.Error!);
        TextureImage.FlipRows(rgba.Value!, width, height);
        var image = new DecodedTexture(width, height, rgba.Value!);
        return Result<ThumbnailImage>.Ok(new ThumbnailImage(TextureThumbnail.Fit(image, side), info.Width, info.Height, TextureFormats.Name(info.Format)));
    }

    private static Result<ThumbnailImage> WholeTexture(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams, int side)
    {
        var decoded = TextureImage.Decode(row, streams, TextureReader.MaxSide);
        if (!decoded.IsOk) return Result<ThumbnailImage>.Fail(decoded.Error!);
        var image = decoded.Value!;
        return Result<ThumbnailImage>.Ok(new ThumbnailImage(TextureThumbnail.Fit(image, side), image.Width, image.Height, "texture"));
    }

    private static Result<byte[]> ReadObject(TextureInfo info, byte[] objectBytes, long offset, long size)
    {
        long start = info.DataOffset + offset;
        if (info.DataOffset < 0 || start + size > objectBytes.Length) return Result<byte[]>.Fail("texture data is shorter than its header says");
        return Result<byte[]>.Ok(objectBytes.AsSpan((int)start, (int)size).ToArray());
    }

    private static Result<byte[]> ReadStream(TextureInfo info, IReadOnlyDictionary<string, StreamSource> streams, long offset, long size)
    {
        string fileName = Path.GetFileName(info.StreamPath);
        if (!streams.TryGetValue(fileName, out var stream)) return Result<byte[]>.Fail($"texture pixels are in {fileName}, which is not loaded");
        long start = info.StreamOffset + offset;
        if (start < 0 || start + size > stream.Length) return Result<byte[]>.Fail($"{fileName} is shorter than the texture data");
        return stream.ReadRange(start, (int)size);
    }
}
