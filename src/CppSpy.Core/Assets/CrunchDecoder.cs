namespace CppSpy.Core.Assets;

internal static class CrunchDecoder
{
    private const int Dxt1Crunched = 28;
    private const int Dxt5Crunched = 29;
    private const int Etc1Crunched = 64;
    private const int Etc2ARgbaCrunched = 65;

    public static bool IsCrunched(int format) => format is Dxt1Crunched or Dxt5Crunched or Etc1Crunched or Etc2ARgbaCrunched;

    public static Result<byte[]> Decode(int textureFormat, int width, int height, ReadOnlySpan<byte> data)
    {
        int crnFormat = textureFormat switch
        {
            Dxt1Crunched => CrunchUnpacker.Dxt1,
            Dxt5Crunched => CrunchUnpacker.Dxt5,
            Etc1Crunched => CrunchUnpacker.Etc1,
            Etc2ARgbaCrunched => CrunchUnpacker.Etc2A,
            _ => -1,
        };
        if (crnFormat < 0) return Result<byte[]>.Fail($"format {textureFormat} is not a crunched format");
        var bytes = data.ToArray();
        var header = CrunchHeader.Parse(bytes);
        if (!header.IsOk) return Result<byte[]>.Fail(header.Error!);
        if (header.Value!.Format != crnFormat)
            return Result<byte[]>.Fail($"crunch data is format {header.Value!.Format}, not the format {textureFormat} texture needs");
        if (header.Value!.Width != width || header.Value!.Height != height)
            return Result<byte[]>.Fail($"crunch data is {header.Value!.Width}x{header.Value!.Height}, not {width}x{height}");
        try
        {
            byte[] blocks = CrunchUnpacker.UnpackLevelZero(bytes, crnFormat, header.Value!);
            return crnFormat switch
            {
                CrunchUnpacker.Dxt1 => DxtDecoder.Dxt1(width, height, blocks),
                CrunchUnpacker.Dxt5 => DxtDecoder.Dxt5(width, height, blocks),
                CrunchUnpacker.Etc1 => EtcDecoder.Etc1ToRgba(width, height, blocks),
                _ => Etc2Decoder.Rgba8(width, height, blocks),
            };
        }
        catch (InvalidDataException exception)
        {
            return Result<byte[]>.Fail(exception.Message);
        }
    }
}
