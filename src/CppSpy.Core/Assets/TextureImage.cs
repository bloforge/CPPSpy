namespace CppSpy.Core.Assets;

public sealed record DecodedTexture(int Width, int Height, byte[] Rgba);

public static class TextureImage
{
    public static bool CanDecode(string typeName) => typeName is "Texture2D" or "Cubemap" or "Texture2DArray" or "CubemapArray" or "Texture3D";

    internal static Result<TextureInfo> ReadInfo(AssetRow row, byte[] bytes) => row.TypeName is "Texture2D" or "Cubemap"
        ? TextureReader.Read(bytes, row.Serialized.UnityVersion, row.Serialized.BigEndian)
        : TextureReader.ReadArray(bytes, row.Serialized.UnityVersion, row.Serialized.BigEndian, row.TypeName);

    public static Result<DecodedTexture> Decode(AssetRow row, IReadOnlyDictionary<string, StreamSource>? streams, int maxSide, int layer = 0, int mip = 0, float exposure = 1f)
    {
        if (!CanDecode(row.TypeName))
            return Result<DecodedTexture>.Fail("only texture objects can be decoded");
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<DecodedTexture>.Fail(bytes.Error!);
        var read = ReadInfo(row, bytes.Value!);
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
        if (layer != 0 || mip != 0)
        {
            var part = SelectImage(texture, layer, mip);
            if (!part.IsOk) return Result<DecodedTexture>.Fail(part.Error!);
            (texture, offset, length) = (part.Value!.Texture, offset + part.Value!.Offset, part.Value!.Length);
        }
        var rgba = TextureDecoder.ToRgba(texture, source.AsSpan(offset, length), exposure);
        if (!rgba.IsOk) return Result<DecodedTexture>.Fail(rgba.Error!);
        FlipRows(rgba.Value!, texture.Width, texture.Height);
        return Result<DecodedTexture>.Ok(new DecodedTexture(texture.Width, texture.Height, rgba.Value!));
    }

    internal static int Levels(TextureInfo texture) => Math.Max(1, texture.MipCount);

    internal static int Layers(TextureInfo texture) => texture.Volume ? 1 : Math.Max(1, texture.ImageCount);

    internal static long? LevelBytes(TextureInfo texture, int level)
    {
        if (TextureDecoder.DataBytes(texture.Format, MipSide(texture.Width, level), MipSide(texture.Height, level)) is not { } slice) return null;
        return texture.Volume ? slice * MipSide(texture.Depth, level) : slice;
    }

    internal static long? ChainBytes(TextureInfo texture)
    {
        long total = 0;
        for (int level = 0; level < Levels(texture); level++)
        {
            if (LevelBytes(texture, level) is not { } bytes) return null;
            total += bytes;
        }
        return total;
    }

    private static int MipSide(int side, int level) => Math.Max(1, side >> level);

    internal static Result<(TextureInfo Texture, int Offset, int Length)> SelectImage(TextureInfo texture, int layer, int mip)
    {
        int layers = texture.Volume ? MipSide(texture.Depth, mip) : Layers(texture);
        if (layer < 0 || layer >= layers) return Result<(TextureInfo, int, int)>.Fail($"layer {layer} is not in the texture");
        if (mip < 0 || mip >= Levels(texture)) return Result<(TextureInfo, int, int)>.Fail($"mip {mip} is not in the texture");
        if (ChainBytes(texture) is not { } chain) return Result<(TextureInfo, int, int)>.Fail($"{TextureFormats.Name(texture.Format)} textures with mips cannot be selected yet");
        long before = 0;
        for (int level = 0; level < mip; level++) before += LevelBytes(texture, level) ?? 0;
        if (TextureDecoder.DataBytes(texture.Format, MipSide(texture.Width, mip), MipSide(texture.Height, mip)) is not { } slice)
            return Result<(TextureInfo, int, int)>.Fail($"{TextureFormats.Name(texture.Format)} textures with mips cannot be selected yet");
        long start = texture.Volume ? before + layer * slice : layer * chain + before;
        long available = texture.IsStreamed ? texture.StreamSize : texture.DataSize;
        if (start + slice > available || start + slice > int.MaxValue) return Result<(TextureInfo, int, int)>.Fail("texture data is shorter than its size");
        var selected = texture with { Width = MipSide(texture.Width, mip), Height = MipSide(texture.Height, mip), MipCount = 1, ImageCount = 1, Volume = false, Depth = 1 };
        return Result<(TextureInfo, int, int)>.Ok((selected, (int)start, (int)slice));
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
