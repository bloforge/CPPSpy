using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public static class TexturePicture
{
    public const int MaxPreviewSide = 8192;

    public static Result<PictureData> Decode(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams, int layer = 0, int mip = 0)
    {
        var summary = TextureSummary.Read(row);
        if (!summary.IsOk) return Result<PictureData>.Fail(summary.Error!);
        var image = TextureImage.Decode(row, streams, MaxPreviewSide, layer, mip);
        if (!image.IsOk) return Result<PictureData>.Fail(image.Error!);
        var texture = image.Value!;
        var info = summary.Value!;
        return Result<PictureData>.Ok(new PictureData(row.Name, texture.Width, texture.Height, info.Format, info.MipCount, info.ImageCount, row.TypeName == "Cubemap", texture.Rgba));
    }

    public static BitmapSource Render(PictureData data, TextureChannel channel, PictureMode mode)
    {
        byte[] source = mode switch
        {
            PictureMode.NoAlpha => NormalMaps.Opaque(data.Rgba),
            PictureMode.NormalRedGreen => NormalMaps.Rebuild(data.Rgba, NormalLayout.RedGreen),
            PictureMode.NormalAlphaGreen => NormalMaps.Rebuild(data.Rgba, NormalLayout.AlphaGreen),
            _ => data.Rgba,
        };
        byte[] bgra = TextureChannels.ToBgra(TextureChannels.Select(source, channel));
        var bitmap = BitmapSource.Create(data.Width, data.Height, 96, 96, PixelFormats.Bgra32, null, bgra, data.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
