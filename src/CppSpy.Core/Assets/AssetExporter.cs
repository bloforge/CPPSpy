using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class AssetExporter
{
    private sealed record Output(byte[] Bytes, string Extension);

    private static readonly UTF8Encoding Utf8 = new(false);

    public static bool CanConvert(AssetRow row) => TextureImage.CanDecode(row.TypeName) || row.TypeName is "AudioClip" or "Mesh" or "Font" or "TextAsset";

    public static string FileNameFor(AssetRow row, ISet<string> used, string extension = ".bin")
    {
        string stem = !string.IsNullOrWhiteSpace(row.Name) ? row.Name : row.ScriptName.Length > 0 ? row.ScriptName : row.TypeName;
        return ModuleFileName.Pick($"{stem}_{row.Object.PathId}{extension}", used);
    }

    public static Result<int> ExportJson(IReadOnlyList<AssetRow> rows, string folder) =>
        WriteAll(rows, folder, row => Text(TreeObjectReader.Json(row.Serialized, row.Object), ".json"));

    public static Result<int> ExportAll(IReadOnlyList<AssetRow> rows, string folder, Il2CppProgram? program = null) =>
        WriteAll(rows, folder, row =>
        {
            if (row.TypeName == "TextAsset") return Wrap(row.Serialized.TextAssetBytes(row.Object), ".bytes");
            if (row.Script is null && !AssetPreview.DecodesFromTree(row)) return Wrap(row.Serialized.ObjectBytes(row.Object), ".bin");
            var values = AssetPreview.ScriptValues(row, program);
            return values.IsOk ? Text(values, ".json") : Wrap(row.Serialized.ObjectBytes(row.Object), ".bin");
        });

    public static Result<int> ExportConverted(IReadOnlyList<AssetRow> rows, string folder, IReadOnlyDictionary<string, StreamSource> streams) =>
        WriteAll(rows, folder, row => Convert(row, streams));

    public static Result<(byte[] Bytes, string Extension)> ConvertOne(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var output = Convert(row, streams);
        return output.IsOk ? Result<(byte[], string)>.Ok((output.Value!.Bytes, output.Value.Extension)) : Result<(byte[], string)>.Fail(output.Error!);
    }

    private static Result<Output> Convert(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        switch (row.TypeName)
        {
            case "Texture2D" or "Cubemap" or "Texture2DArray" or "CubemapArray" or "Texture3D":
                return Wrap(TextureExporter.Png(row, streams), ".png");
            case "TextAsset":
                var textBytes = row.Serialized.TextAssetBytes(row.Object);
                return textBytes.IsOk ? Wrap(textBytes, TextAssetContent.Extension(textBytes.Value!)) : Result<Output>.Fail(textBytes.Error!);
            case "Mesh":
                var mesh = MeshReader.Read(row.Serialized, row.Object, streams);
                return mesh.IsOk ? Text(Result<string>.Ok(MeshObj.Write(mesh.Value!)), ".obj") : Result<Output>.Fail(mesh.Error!);
            case "AudioClip":
                var clip = AudioClipReader.Read(row.Serialized, row.Object);
                if (!clip.IsOk) return Result<Output>.Fail(clip.Error!);
                var sound = AudioClipReader.ToExport(clip.Value!, streams);
                return sound.IsOk ? Result<Output>.Ok(new Output(sound.Value!.Bytes, sound.Value.Extension)) : Result<Output>.Fail(sound.Error!);
            case "Font":
                var raw = row.Serialized.ObjectBytes(row.Object);
                var font = raw.IsOk ? FontFile.Extract(raw.Value!) : raw;
                return font.IsOk ? Wrap(font, FontFile.Extension(font.Value!)) : Result<Output>.Fail(font.Error!);
            default:
                return Result<Output>.Fail($"{row.TypeName} objects cannot be converted");
        }
    }

    private static Result<Output> Wrap(Result<byte[]> bytes, string extension) =>
        bytes.IsOk ? Result<Output>.Ok(new Output(bytes.Value!, extension)) : Result<Output>.Fail(bytes.Error!);

    private static Result<Output> Text(Result<string> text, string extension) =>
        text.IsOk ? Result<Output>.Ok(new Output(Utf8.GetBytes(text.Value!), extension)) : Result<Output>.Fail(text.Error!);

    private static Result<int> WriteAll(IReadOnlyList<AssetRow> rows, string folder, Func<AssetRow, Result<Output>> make)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string? failure = null;
        int written = 0;
        foreach (var row in rows)
        {
            var output = make(row);
            if (!output.IsOk)
            {
                failure ??= output.Error;
                continue;
            }
            string name = FileNameFor(row, used, output.Value!.Extension);
            string target = Path.GetFullPath(Path.Combine(folder, name));
            if (!string.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase)) return Result<int>.Fail("export name would leave the folder");
            try
            {
                File.WriteAllBytes(target, output.Value.Bytes);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<int>.Fail($"cannot write {name}: {exception.Message}");
            }
            written++;
        }
        return written == 0 && failure is not null ? Result<int>.Fail(failure) : Result<int>.Ok(written);
    }
}
