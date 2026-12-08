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
        var picture = await Task.Run(() => TexturePicture.Create(context.Row, context.Catalog.Streams));
        return picture.IsOk
            ? Result<FrameworkElement>.Ok(new PictureView(picture.Value!))
            : Result<FrameworkElement>.Fail(picture.Error!);
    }
}
