using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;

namespace CppSpy.App.AssetViews;

public static class MeshSnapshot
{
    public static Result<string> Save(FrameworkElement element, string path)
    {
        int width = Math.Max(1, (int)element.ActualWidth);
        int height = Math.Max(1, (int)element.ActualHeight);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        try
        {
            using var stream = File.Create(path);
            encoder.Save(stream);
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string>.Fail($"cannot write {Path.GetFileName(path)}: {exception.Message}");
        }
    }
}
