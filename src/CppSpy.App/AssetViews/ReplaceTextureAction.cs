using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.AssetViews;

public sealed class ReplaceTextureAction : IAssetAction
{
    private const int MaxSide = 8192;

    private sealed record Picture(int Width, int Height, byte[] Rgba);

    public string Header => "Replace texture from image...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "Texture2D";

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var dialog = new OpenFileDialog
        {
            Title = "Choose an image",
            Filter = "Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string path = dialog.FileName;
        context.Status("reading image...");
        var picture = await Task.Run(() => ReadPicture(path));
        if (!picture.IsOk)
        {
            context.Status(picture.Error!);
            return;
        }
        var image = picture.Value!;
        context.Status($"encoding {row.Name}...");
        var encoded = await Task.Run(() => TextureEncoder.EncodeRgba32(row, image.Width, image.Height, image.Rgba));
        if (!encoded.IsOk)
        {
            context.Status(encoded.Error!);
            return;
        }
        context.Edits.Stage(row, encoded.Value!, "texture");
        context.Refresh();
        context.Status($"texture {row.Name} replaced with {image.Width}x{image.Height} rgba32");
    }

    private static Result<Picture> ReadPicture(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return Result<Picture>.Fail("image has no pixels");
            var frame = decoder.Frames[0];
            if (frame.PixelWidth is < 1 or > MaxSide || frame.PixelHeight is < 1 or > MaxSide)
                return Result<Picture>.Fail($"image {frame.PixelWidth}x{frame.PixelHeight} is larger than {MaxSide} pixels a side");
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int stride = frame.PixelWidth * 4;
            var rgba = new byte[stride * frame.PixelHeight];
            converted.CopyPixels(rgba, stride, 0);
            for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
            return Result<Picture>.Ok(new Picture(frame.PixelWidth, frame.PixelHeight, rgba));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FileFormatException)
        {
            return Result<Picture>.Fail($"cannot read the image: {exception.Message}");
        }
    }
}
