using System.Windows;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class TextureViewer : IAssetViewer
{
    public bool CanShow(AssetRow row) => row.TypeName is "Texture2D" or "Cubemap";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var row = context.Row;
        var streams = context.Catalog.Streams;
        Task<Result<PictureData>> Load(int layer, int mip) => Task.Run(() => TexturePicture.Decode(row, streams, layer, mip));
        var picture = await Load(0, 0);
        if (!picture.IsOk) return Result<FrameworkElement>.Fail(picture.Error!);
        var data = picture.Value!;
        var bitmap = await Task.Run(() => TexturePicture.Render(data, TextureChannel.Color, PictureMode.AsIs));
        void OpenTab() => (System.Windows.Application.Current.MainWindow as MainWindow)?.OpenPicture(row, context.Shown?.Invoke() ?? new[] { row }, context.Catalog);
        return Result<FrameworkElement>.Ok(new PictureView(data, bitmap, Load, OpenTab));
    }
}
