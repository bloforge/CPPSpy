namespace CppSpy.Core.Assets;

internal static class TextureDecoder
{
    private const int BandRows = 120;
    private const int Alpha8Format = 1;
    private const int Rgb24Format = 3;
    private const int Rgba32Format = 4;
    private const int Argb32Format = 5;
    private const int Bgra32Format = 14;
    private const int R8Format = 63;
    private const int Etc1Format = 34;
    private const int Etc2RgbFormat = 45;
    private const int Etc2Rgba1Format = 46;
    private const int Etc2Rgba8Format = 47;
    private const int Argb4444Format = 2;
    private const int Rgb565Format = 7;
    private const int Dxt1Format = 10;
    private const int Dxt5Format = 12;
    private const int Rgba4444Format = 13;
    private const int RgbaHalfFormat = 17;
    private const int Bc4Format = 26;
    private const int Bc5Format = 27;
    private const int EacRFormat = 41;
    private const int EacRSignedFormat = 42;
    private const int EacRgFormat = 43;
    private const int EacRgSignedFormat = 44;
    private const int Bc7Format = 25;
    private const int Bc6hFormat = 24;
    private const int Bgr24Format = 8;
    private const int R16Format = 9;
    private const int Rg16Format = 62;
    private const int Rg32Format = 72;
    private const int Rgb48Format = 73;
    private const int Rgba64Format = 74;
    private const int RHalfFormat = 15;
    private const int RgHalfFormat = 16;
    private const int RFloatFormat = 18;
    private const int RgFloatFormat = 19;
    private const int Rgb9e5Format = 22;
    private const int RgbFloatFormat = 23;
    private const int RgbaFloatFormat = 20;
    private const int ArgbFloatFormat = 6;

    private static readonly Dictionary<int, (int BytesPerPixel, int[] Source)> Layouts = new()
    {
        [Alpha8Format] = (1, [-1, -1, -1, 0]),
        [Rgb24Format] = (3, [0, 1, 2, -1]),
        [Rgba32Format] = (4, [0, 1, 2, 3]),
        [Argb32Format] = (4, [1, 2, 3, 0]),
        [Bgra32Format] = (4, [2, 1, 0, 3]),
        [R8Format] = (1, [0, 0, 0, -1]),
        [Bgr24Format] = (3, [2, 1, 0, -1]),
    };

    private static int? AstcBlockSize(int format)
    {
        int[] sizes = [4, 5, 6, 8, 10, 12];
        if (format is >= 48 and <= 59) return sizes[(format - 48) % 6];
        if (format is >= 66 and <= 71) return sizes[format - 66];
        return null;
    }

    public static Result<byte[]> ToRgba(TextureInfo texture, ReadOnlySpan<byte> data, float exposure = 1f)
    {
        if (BlockOf(texture.Format) is not { } block || texture.Width < 1 || texture.Height <= BandRows) return DecodeBand(texture, data, exposure);
        int rows = BandRows / block.Side * block.Side;
        long bandBytes = (long)((texture.Width + block.Side - 1) / block.Side) * (rows / block.Side) * block.Bytes;
        int bands = (texture.Height + rows - 1) / rows;
        int lastRows = texture.Height - (bands - 1) * rows;
        long needed = bandBytes * (bands - 1) + bandBytes / (rows / block.Side) * ((lastRows + block.Side - 1) / block.Side);
        long size = (long)texture.Width * texture.Height * 4;
        if (needed > data.Length || size > Array.MaxLength) return DecodeBand(texture, data, exposure);

        byte[] source = data[..(int)needed].ToArray();
        var rgba = new byte[size];
        var errors = new string?[bands];
        Parallel.For(0, bands, i =>
        {
            int from = (int)(i * bandBytes);
            int length = (int)Math.Min(bandBytes, needed - from);
            var part = DecodeBand(texture with { Height = i == bands - 1 ? lastRows : rows }, source.AsSpan(from, length), exposure);
            if (part.IsOk) part.Value!.CopyTo(rgba, (long)i * rows * texture.Width * 4);
            else errors[i] = part.Error;
        });
        return errors.FirstOrDefault(error => error is not null) is { } failure ? Result<byte[]>.Fail(failure) : Result<byte[]>.Ok(rgba);
    }

    private static readonly Dictionary<int, int> PackedBytesPerPixel = new()
    {
        [2] = 2,
        [7] = 2,
        [9] = 2,
        [13] = 2,
        [15] = 2,
        [16] = 4,
        [17] = 8,
        [18] = 4,
        [19] = 8,
        [20] = 16,
        [22] = 4,
        [23] = 12,
        [62] = 2,
        [72] = 4,
        [73] = 6,
        [74] = 8,
    };

    public static long? DataBytes(int format, int width, int height)
    {
        if (width < 1 || height < 1) return null;
        if (BlockOf(format) is { } block)
            return (long)((width + block.Side - 1) / block.Side) * ((height + block.Side - 1) / block.Side) * block.Bytes;
        if (Layouts.TryGetValue(format, out var layout)) return (long)width * height * layout.BytesPerPixel;
        return PackedBytesPerPixel.TryGetValue(format, out int bytesPerPixel) ? (long)width * height * bytesPerPixel : null;
    }

    private static (int Side, int Bytes)? BlockOf(int format) => format switch
    {
        Etc1Format or Etc2RgbFormat or Etc2Rgba1Format or Dxt1Format => (4, 8),
        Etc2Rgba8Format or Dxt5Format or Bc5Format or Bc6hFormat or Bc7Format or EacRgFormat or EacRgSignedFormat => (4, 16),
        Bc4Format or EacRFormat or EacRSignedFormat => (4, 8),
        _ => AstcBlockSize(format) is { } side ? (side, 16) : null,
    };

    private static Result<byte[]> DecodeBand(TextureInfo texture, ReadOnlySpan<byte> data, float exposure)
    {
        switch (texture.Format)
        {
            case Etc1Format: return EtcDecoder.Etc1ToRgba(texture.Width, texture.Height, data);
            case Etc2RgbFormat: return Etc2Decoder.Rgb(texture.Width, texture.Height, data);
            case Etc2Rgba1Format: return Etc2Decoder.Rgba1(texture.Width, texture.Height, data);
            case Etc2Rgba8Format: return Etc2Decoder.Rgba8(texture.Width, texture.Height, data);
            case Rgb565Format: return PackedDecoder.Rgb565(texture.Width, texture.Height, data);
            case Argb4444Format: return PackedDecoder.Argb4444(texture.Width, texture.Height, data);
            case Rgba4444Format: return PackedDecoder.Rgba4444(texture.Width, texture.Height, data);
            case RgbaHalfFormat: return FloatFormatDecoder.RgbaHalf(texture.Width, texture.Height, data, exposure);
            case ArgbFloatFormat: return FloatFormatDecoder.ArgbFloat(texture.Width, texture.Height, data, exposure);
            case Dxt1Format: return DxtDecoder.Dxt1(texture.Width, texture.Height, data);
            case Dxt5Format: return DxtDecoder.Dxt5(texture.Width, texture.Height, data);
            case Bc4Format: return BcDecoder.Bc4(texture.Width, texture.Height, data);
            case Bc5Format: return BcDecoder.Bc5(texture.Width, texture.Height, data);
            case Bc6hFormat: return Bc6hDecoder.Unsigned(texture.Width, texture.Height, data, exposure);
            case Bc7Format: return Bc7Decoder.Decode(texture.Width, texture.Height, data);
            case EacRFormat: return BcDecoder.EacR(texture.Width, texture.Height, data);
            case EacRSignedFormat: return BcDecoder.EacRSigned(texture.Width, texture.Height, data);
            case EacRgFormat: return BcDecoder.EacRg(texture.Width, texture.Height, data);
            case EacRgSignedFormat: return BcDecoder.EacRgSigned(texture.Width, texture.Height, data);
            case R16Format: return IntegerFormatDecoder.Sixteen(texture.Width, texture.Height, data);
            case Rg16Format: return IntegerFormatDecoder.Rg16(texture.Width, texture.Height, data);
            case Rg32Format: return IntegerFormatDecoder.Rg32(texture.Width, texture.Height, data);
            case Rgb48Format: return IntegerFormatDecoder.Rgb48(texture.Width, texture.Height, data);
            case Rgba64Format: return IntegerFormatDecoder.Rgba64(texture.Width, texture.Height, data);
            case RHalfFormat: return FloatFormatDecoder.RHalf(texture.Width, texture.Height, data, exposure);
            case RgHalfFormat: return FloatFormatDecoder.RgHalf(texture.Width, texture.Height, data, exposure);
            case RFloatFormat: return FloatFormatDecoder.RFloat(texture.Width, texture.Height, data, exposure);
            case RgFloatFormat: return FloatFormatDecoder.RgFloat(texture.Width, texture.Height, data, exposure);
            case RgbFloatFormat: return FloatFormatDecoder.RgbFloat(texture.Width, texture.Height, data, exposure);
            case RgbaFloatFormat: return FloatFormatDecoder.RgbaFloat(texture.Width, texture.Height, data, exposure);
            case Rgb9e5Format: return FloatFormatDecoder.Rgb9e5(texture.Width, texture.Height, data, exposure);
        }
        if (CrunchDecoder.IsCrunched(texture.Format)) return CrunchDecoder.Decode(texture.Format, texture.Width, texture.Height, data);
        if (AstcBlockSize(texture.Format) is { } block) return AstcDecoder.Decode(texture.Width, texture.Height, block, block, data);
        if (!Layouts.TryGetValue(texture.Format, out var layout))
            return Result<byte[]>.Fail($"{TextureFormats.Name(texture.Format)} textures cannot be decoded yet");
        long pixels = (long)texture.Width * texture.Height;
        if (pixels > int.MaxValue / 4 || data.Length < pixels * layout.BytesPerPixel)
            return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[pixels * 4];
        int[] source = layout.Source;
        for (int pixel = 0; pixel < pixels; pixel++)
        {
            int from = pixel * layout.BytesPerPixel;
            int to = pixel * 4;
            for (int channel = 0; channel < 4; channel++)
                rgba[to + channel] = source[channel] < 0 ? (byte)255 : data[from + source[channel]];
        }
        return Result<byte[]>.Ok(rgba);
    }
}
