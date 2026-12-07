using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public static class TexturePicture
{
    public const int MaxPreviewSide = 8192;

    public static Result<BitmapSource> Create(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var image = TextureImage.Decode(row, streams, MaxPreviewSide);
        if (!image.IsOk) return Result<BitmapSource>.Fail(image.Error!);
        byte[] bgra = image.Value!.Rgba;
        for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        var bitmap = BitmapSource.Create(image.Value.Width, image.Value.Height, 96, 96, PixelFormats.Bgra32, null, bgra, image.Value.Width * 4);
        bitmap.Freeze();
        return Result<BitmapSource>.Ok(bitmap);
    }
}
