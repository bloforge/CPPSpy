using System.IO;
using System.Text;

namespace CppSpy.Core.Assets;

public static class AssetBatchExport
{
    public sealed record Failure(string Name, string Reason);

    public sealed record Summary(int Written, int Attempted, bool Cancelled, IReadOnlyList<Failure> Failures, string? ReportPath);

    public const string ReportName = "export-report.txt";

    public static string FolderFor(AssetRow row) => row.TypeName switch
    {
        "Texture2D" or "Cubemap" or "Texture2DArray" or "CubemapArray" or "Texture3D" or "Sprite" => "pictures",
        "AudioClip" => "sounds",
        "Mesh" => "models",
        "Font" => "fonts",
        "TextAsset" => "text",
        _ => string.Empty,
    };

    public static Summary Run(IReadOnlyList<AssetRow> rows, AssetCatalog catalog, string root, IProgress<int>? progress, CancellationToken token)
    {
        var failures = new List<Failure>();
        var used = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        int written = 0;
        int attempted = 0;
        bool cancelled = false;
        foreach (var row in rows)
        {
            if (token.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
            attempted++;
            var saved = SaveOne(row, catalog, root, used);
            if (saved.IsOk) written++;
            else failures.Add(new Failure(Label(row), saved.Error!));
            progress?.Report(attempted);
        }
        string? report = WriteReport(root, failures);
        return new Summary(written, attempted, cancelled, failures, report);
    }

    private static Result<int> SaveOne(AssetRow row, AssetCatalog catalog, string root, Dictionary<string, HashSet<string>> used)
    {
        string folder = FolderFor(row);
        if (folder.Length == 0) return Result<int>.Fail($"{row.TypeName} objects cannot be exported");
        var output = ConvertRow(row, catalog);
        if (!output.IsOk) return Result<int>.Fail(output.Error!);
        string directory = Path.GetFullPath(Path.Combine(root, folder));
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<int>.Fail($"cannot create the {folder} folder: {exception.Message}");
        }
        if (!used.TryGetValue(folder, out var names)) used[folder] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string name = AssetExporter.FileNameFor(row, names, output.Value!.Extension);
        string target = Path.GetFullPath(Path.Combine(directory, name));
        if (!string.Equals(Path.GetDirectoryName(target), directory, StringComparison.OrdinalIgnoreCase)) return Result<int>.Fail("export name would leave the folder");
        try
        {
            File.WriteAllBytes(target, output.Value.Bytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<int>.Fail($"cannot write {name}: {exception.Message}");
        }
        return Result<int>.Ok(1);
    }

    private static Result<(byte[] Bytes, string Extension)> ConvertRow(AssetRow row, AssetCatalog catalog)
    {
        try
        {
            if (row.TypeName != "Sprite") return AssetExporter.ConvertOne(row, catalog.Streams);
            var png = SpriteImage.Png(catalog, row);
            return png.IsOk ? Result<(byte[], string)>.Ok((png.Value!, ".png")) : Result<(byte[], string)>.Fail(png.Error!);
        }
        catch (Exception exception) when (ThumbnailDecoder.IsExpected(exception))
        {
            return Result<(byte[], string)>.Fail(exception.Message);
        }
    }

    private static string Label(AssetRow row) =>
        $"{row.File}: {(row.Name.Length > 0 ? row.Name : row.TypeName)} #{row.Object.PathId}";

    private static string? WriteReport(string root, IReadOnlyList<Failure> failures)
    {
        if (failures.Count == 0) return null;
        string path = Path.GetFullPath(Path.Combine(root, ReportName));
        var lines = failures.Select(failure => $"{failure.Name} - {failure.Reason}");
        try
        {
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
            foreach (var line in lines) writer.WriteLine(line);
            return path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
