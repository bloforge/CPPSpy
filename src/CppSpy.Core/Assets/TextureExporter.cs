namespace CppSpy.Core.Assets;

public static class TextureExporter
{
    public static Result<byte[]> Png(AssetRow row)
    {
        if (row.TypeName != "Texture2D") return Result<byte[]>.Fail("only Texture2D objects can be exported as png");
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<byte[]>.Fail(bytes.Error!);
        var read = TextureReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
        if (!read.IsOk) return Result<byte[]>.Fail(read.Error!);
        var texture = read.Value!;
        if (texture.IsStreamed) return Result<byte[]>.Fail("texture pixels are in a .resS file, which is not read yet");
        var rgba = TextureDecoder.ToRgba(texture, bytes.Value!.AsSpan(texture.DataOffset, texture.DataSize));
        if (!rgba.IsOk) return Result<byte[]>.Fail(rgba.Error!);
        return PngWriter.Encode(texture.Width, texture.Height, rgba.Value!);
    }

    public static Result<int> ExportAll(IReadOnlyList<AssetRow> rows, string folder)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        int written = 0;
        foreach (var row in rows)
        {
            var png = Png(row);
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
