using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public static class TexturePicture
{
    public const int MaxPreviewSide = 8192;

    public static Result<PictureData> Decode(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var summary = TextureSummary.Read(row);
        if (!summary.IsOk) return Result<PictureData>.Fail(summary.Error!);
        var image = TextureImage.Decode(row, streams, MaxPreviewSide);
        if (!image.IsOk) return Result<PictureData>.Fail(image.Error!);
        var texture = image.Value!;
        return Result<PictureData>.Ok(new PictureData(row.Name, texture.Width, texture.Height, summary.Value!.Format, summary.Value.MipCount, texture.Rgba));
    }

    public static BitmapSource Render(PictureData data, TextureChannel channel)
    {
        byte[] bgra = TextureChannels.ToBgra(TextureChannels.Select(data.Rgba, channel));
        var bitmap = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Bgra32, null, bgra, data.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
