using System.Windows;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class TextureViewer : IAssetViewer
{
    public bool CanShow(AssetRow row) => row.TypeName == "Texture2D";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var picture = await Task.Run(() => TexturePicture.Decode(context.Row, context.Catalog.Streams));
        if (!picture.IsOk) return Result<FrameworkElement>.Fail(picture.Error!);
        var data = picture.Value!;
        var bitmap = await Task.Run(() => TexturePicture.Render(data, TextureChannel.Color));
        return Result<FrameworkElement>.Ok(new PictureView(data, bitmap));
    }
}
