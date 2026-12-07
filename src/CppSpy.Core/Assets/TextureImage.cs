namespace CppSpy.Core.Assets;

public sealed record DecodedTexture(int Width, int Height, byte[] Rgba);

public static class TextureImage
{
    public static Result<DecodedTexture> Decode(AssetRow row, IReadOnlyDictionary<string, StreamSource>? streams, int maxSide)
    {
        if (row.TypeName != "Texture2D") return Result<DecodedTexture>.Fail("only Texture2D objects can be decoded");
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<DecodedTexture>.Fail(bytes.Error!);
        var read = TextureReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
        if (!read.IsOk) return Result<DecodedTexture>.Fail(read.Error!);
        var texture = read.Value!;
        if (texture.Width > maxSide || texture.Height > maxSide)
            return Result<DecodedTexture>.Fail($"texture {texture.Width}x{texture.Height} is larger than {maxSide} pixels a side");
        byte[] source = bytes.Value!;
        int offset = texture.DataOffset;
        int length = texture.DataSize;
        if (texture.IsStreamed)
        {
            var pixels = StreamPixels(texture, streams);
            if (!pixels.IsOk) return Result<DecodedTexture>.Fail(pixels.Error!);
            source = pixels.Value!;
            offset = 0;
            length = source.Length;
        }
        var rgba = TextureDecoder.ToRgba(texture, source.AsSpan(offset, length));
        if (!rgba.IsOk) return Result<DecodedTexture>.Fail(rgba.Error!);
        FlipRows(rgba.Value!, texture.Width, texture.Height);
        return Result<DecodedTexture>.Ok(new DecodedTexture(texture.Width, texture.Height, rgba.Value!));
    }

    internal static void FlipRows(byte[] rgba, int width, int height)
    {
        int stride = width * 4;
        var row = new byte[stride];
        for (int top = 0, bottom = height - 1; top < bottom; top++, bottom--)
        {
            var upper = rgba.AsSpan(top * stride, stride);
            var lower = rgba.AsSpan(bottom * stride, stride);
            upper.CopyTo(row);
            lower.CopyTo(upper);
            row.AsSpan().CopyTo(lower);
        }
    }

    private static Result<byte[]> StreamPixels(TextureInfo texture, IReadOnlyDictionary<string, StreamSource>? streams)
    {
        string fileName = Path.GetFileName(texture.StreamPath);
        if (streams is null || !streams.TryGetValue(fileName, out var stream))
            return Result<byte[]>.Fail($"texture pixels are in {fileName}, which is not loaded");
        if (texture.StreamOffset > stream.Length || texture.StreamSize > stream.Length - texture.StreamOffset)
            return Result<byte[]>.Fail($"{fileName} is shorter than the texture data");
        if (texture.StreamSize > int.MaxValue) return Result<byte[]>.Fail($"texture data in {fileName} is too large to read");
        return stream.ReadRange(texture.StreamOffset, (int)texture.StreamSize);
    }
}
