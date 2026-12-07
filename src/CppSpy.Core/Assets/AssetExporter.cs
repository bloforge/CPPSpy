using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class AssetExporter
{
    public static Result<byte[]> Bytes(AssetRow row) =>
        row.TypeName == "TextAsset" ? row.Serialized.TextAssetBytes(row.Object) : row.Serialized.ObjectBytes(row.Object);

    public static string FileNameFor(AssetRow row, ISet<string> used)
    {
        string stem = string.IsNullOrWhiteSpace(row.Name) ? row.TypeName : row.Name;
        string extension = row.TypeName == "TextAsset" ? ".bytes" : ".bin";
        return ModuleFileName.Pick($"{stem}_{row.Object.PathId}{extension}", used);
    }

    public static Result<int> ExportAll(IReadOnlyList<AssetRow> rows, string folder)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        int written = 0;
        foreach (var row in rows)
        {
            var bytes = Bytes(row);
            if (!bytes.IsOk) return Result<int>.Fail(bytes.Error!);
            string name = FileNameFor(row, used);
            string target = Path.GetFullPath(Path.Combine(folder, name));
            if (!string.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase)) return Result<int>.Fail("export name would leave the folder");
            try
            {
                File.WriteAllBytes(target, bytes.Value!);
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
