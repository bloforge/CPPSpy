namespace CppSpy.Core.Assets;

public static class TextureExporter
{
    public static Result<byte[]> Png(AssetRow row, IReadOnlyDictionary<string, StreamSource>? streams = null)
    {
        var image = TextureImage.Decode(row, streams, TextureReader.MaxSide);
        if (!image.IsOk) return Result<byte[]>.Fail(image.Error!);
        return PngWriter.Encode(image.Value!.Width, image.Value!.Height, image.Value!.Rgba);
    }
}
