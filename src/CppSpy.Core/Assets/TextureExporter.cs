namespace CppSpy.Core.Assets;

public static class TextureExporter
{
    public static Result<byte[]> Png(AssetRow row, IReadOnlyDictionary<string, StreamSource>? streams = null)
    {
        var image = TextureImage.Decode(row, streams, TextureReader.MaxSide);
        if (!image.IsOk) return Result<byte[]>.Fail(image.Error!);
        return PngWriter.Encode(image.Value!.Width, image.Value!.Height, image.Value!.Rgba);
    }

    public static Result<int> ExportAll(IReadOnlyList<AssetRow> rows, string folder, IReadOnlyDictionary<string, StreamSource>? streams = null)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        int written = 0;
        foreach (var row in rows)
        {
            var png = Png(row, streams);
            if (!png.IsOk) return Result<int>.Fail(png.Error!);
            string name = Path.ChangeExtension(AssetExporter.FileNameFor(row, used), ".png");
            string target = Path.GetFullPath(Path.Combine(folder, name));
            if (!string.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase)) return Result<int>.Fail("export name would leave the folder");
            try
            {
                File.WriteAllBytes(target, png.Value!);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<int>.Fail($"cannot write {name}: {exception.Message}");
            }
            written++;
        }
        return Result<int>.Ok(written);
    }
}
