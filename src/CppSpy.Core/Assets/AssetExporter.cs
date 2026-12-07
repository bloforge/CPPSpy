using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class AssetExporter
{
    public static Result<byte[]> Bytes(AssetRow row) => row.TypeName switch
    {
        "TextAsset" => row.Serialized.TextAssetBytes(row.Object),
        "Font" => FontBytes(row),
        _ => row.Serialized.ObjectBytes(row.Object),
    };

    private static Result<byte[]> FontBytes(AssetRow row)
    {
        var raw = row.Serialized.ObjectBytes(row.Object);
        return raw.IsOk ? FontFile.Extract(raw.Value!) : raw;
    }

    public static string FileNameFor(AssetRow row, ISet<string> used, bool json = false, byte[]? data = null)
    {
        string stem = !string.IsNullOrWhiteSpace(row.Name) ? row.Name : row.ScriptName.Length > 0 ? row.ScriptName : row.TypeName;
        string extension = json ? ".json" : row.TypeName == "TextAsset" ? ".bytes" : row.TypeName == "Font" && data is not null ? FontFile.Extension(data) : ".bin";
        return ModuleFileName.Pick($"{stem}_{row.Object.PathId}{extension}", used);
    }

    public static Result<int> ExportJson(IReadOnlyList<AssetRow> rows, string folder)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        int written = 0;
        foreach (var row in rows)
        {
            var json = TreeObjectReader.Json(row.Serialized, row.Object);
            if (!json.IsOk) return Result<int>.Fail(json.Error!);
            string name = FileNameFor(row, used, json: true);
            string target = Path.GetFullPath(Path.Combine(folder, name));
            if (!string.Equals(Path.GetDirectoryName(target), root, StringComparison.OrdinalIgnoreCase)) return Result<int>.Fail("export name would leave the folder");
            try
            {
                File.WriteAllText(target, json.Value!, new System.Text.UTF8Encoding(false));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<int>.Fail($"cannot write {name}: {exception.Message}");
            }
            written++;
        }
        return Result<int>.Ok(written);
    }

    public static Result<int> ExportAll(IReadOnlyList<AssetRow> rows, string folder, Il2CppProgram? program = null)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        int written = 0;
        foreach (var row in rows)
        {
            var values = row.Script is null && !AssetPreview.DecodesFromTree(row) ? null : AssetPreview.ScriptValues(row, program).Value;
            var bytes = values is null ? Bytes(row) : Result<byte[]>.Ok(System.Text.Encoding.UTF8.GetBytes(values));
            if (!bytes.IsOk) return Result<int>.Fail(bytes.Error!);
            string name = FileNameFor(row, used, values is not null, bytes.Value);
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
