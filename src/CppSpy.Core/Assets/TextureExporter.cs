namespace CppSpy.Core.Assets;

public static class TextureExporter
{
    public static Result<byte[]> Png(AssetRow row, IReadOnlyDictionary<string, byte[]>? streams = null)
    {
        if (row.TypeName != "Texture2D") return Result<byte[]>.Fail("only Texture2D objects can be exported as png");
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<byte[]>.Fail(bytes.Error!);
        var read = TextureReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
        if (!read.IsOk) return Result<byte[]>.Fail(read.Error!);
        var texture = read.Value!;
        byte[] source = bytes.Value!;
        int offset = texture.DataOffset;
        int length = texture.DataSize;
        if (texture.IsStreamed)
        {
            var stream = StreamFor(texture, streams);
            if (!stream.IsOk) return Result<byte[]>.Fail(stream.Error!);
            source = stream.Value!;
            offset = (int)texture.StreamOffset;
            length = (int)texture.StreamSize;
        }
        var rgba = TextureDecoder.ToRgba(texture, source.AsSpan(offset, length));
        if (!rgba.IsOk) return Result<byte[]>.Fail(rgba.Error!);
        return PngWriter.Encode(texture.Width, texture.Height, rgba.Value!);
    }

    public static Result<int> ExportAll(IReadOnlyList<AssetRow> rows, string folder, IReadOnlyDictionary<string, byte[]>? streams = null)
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

    private static Result<byte[]> StreamFor(TextureInfo texture, IReadOnlyDictionary<string, byte[]>? streams)
    {
        string fileName = Path.GetFileName(texture.StreamPath);
        if (streams is null || !streams.TryGetValue(fileName, out var stream))
            return Result<byte[]>.Fail($"texture pixels are in {fileName}, which is not loaded");
        if (texture.StreamOffset > stream.Length || texture.StreamSize > stream.Length - texture.StreamOffset)
            return Result<byte[]>.Fail($"{fileName} is shorter than the texture data");
        return Result<byte[]>.Ok(stream);
    }
}
