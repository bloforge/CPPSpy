using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class PictureExportAction : IAssetAction
{
    private sealed record PictureJob(AssetRow Row, int Layer, int Mip, string FileName);

    public string Header => "Save pictures...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count > 0 && rows.All(row => row.TypeName is "Texture2D" or "Cubemap");

    public async Task RunAsync(AssetActionContext context)
    {
        var options = new PictureExportDialog(context.Owner, context.Rows.Count);
        if (options.ShowDialog() != true) return;
        var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the folder for the pictures" };
        if (folder.ShowDialog(context.Owner) != true) return;
        string directory = folder.FolderName;
        PictureFileFormat format = options.Format;
        bool all = options.AllLevels;
        var rows = context.Rows.ToList();
        var jobs = await Task.Run(() => Plan(rows, all));
        var saved = 0;
        var failures = new List<string>();
        for (int i = 0; i < jobs.Count; i++)
        {
            var job = jobs[i];
            context.Status($"saving picture {i + 1} of {jobs.Count}...");
            var result = await Task.Run(() => Save(context.Catalog.Streams, job, directory, format));
            if (result.IsOk) saved++;
            else failures.Add($"{job.FileName}: {result.Error}");
        }
        context.Status(failures.Count == 0 ? $"saved {saved} pictures" : $"saved {saved} of {jobs.Count} pictures, {failures.Count} failed");
        if (failures.Count > 0)
            MessageBox.Show(context.Owner, string.Join("\n", failures.Take(10)), "Some pictures were not saved", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static List<PictureJob> Plan(IReadOnlyList<AssetRow> rows, bool all)
    {
        var jobs = new List<PictureJob>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            int layers = 1, mips = 1;
            if (all && TextureSummary.Read(row) is { IsOk: true, Value: { } summary })
            {
                layers = Math.Max(1, summary.ImageCount);
                mips = Math.Max(1, summary.MipCount);
            }
            string stem = UniqueStem(SafeName(row.Name), row.Object.PathId, used);
            for (int layer = 0; layer < layers; layer++)
            {
                for (int mip = 0; mip < mips; mip++)
                {
                    string name = stem;
                    if (layers > 1) name += "_" + (row.TypeName == "Cubemap" ? CubeCross.FaceName(layer) : $"layer{layer}");
                    if (mips > 1) name += $"_mip{mip}";
                    jobs.Add(new PictureJob(row, layer, mip, name));
                }
            }
        }
        return jobs;
    }

    private static Result<string> Save(IReadOnlyDictionary<string, StreamSource> streams, PictureJob job, string directory, PictureFileFormat format)
    {
        var decoded = TexturePicture.Decode(job.Row, streams, job.Layer, job.Mip);
        if (!decoded.IsOk) return Result<string>.Fail(decoded.Error!);
        var encoded = Encode(decoded.Value!, format);
        if (!encoded.IsOk) return Result<string>.Fail(encoded.Error!);
        string path = Path.Combine(directory, job.FileName + Extension(format));
        try
        {
            File.WriteAllBytes(path, encoded.Value!);
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string>.Fail(exception.Message);
        }
    }

    private static Result<byte[]> Encode(PictureData data, PictureFileFormat format)
    {
        if (format == PictureFileFormat.Tga) return TgaWriter.Encode(data.Rgba, data.Width, data.Height);
        var bitmap = TexturePicture.Render(data, TextureChannel.Color, PictureMode.AsIs);
        BitmapSource frame = bitmap;
        BitmapEncoder encoder = new PngBitmapEncoder();
        if (format == PictureFileFormat.Jpg)
        {
            frame = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr32, null, 0);
            encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        }
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return Result<byte[]>.Ok(stream.ToArray());
    }

    private static string Extension(PictureFileFormat format) => format switch
    {
        PictureFileFormat.Jpg => ".jpg",
        PictureFileFormat.Tga => ".tga",
        _ => ".png",
    };

    private static string UniqueStem(string stem, long pathId, HashSet<string> used)
    {
        if (used.Add(stem)) return stem;
        string candidate = $"{stem}_{pathId}";
        for (int n = 2; !used.Add(candidate); n++) candidate = $"{stem}_{pathId}_{n}";
        return candidate;
    }

    private static string SafeName(string name)
    {
        string text = string.IsNullOrWhiteSpace(name) ? "texture" : name;
        foreach (char character in System.IO.Path.GetInvalidFileNameChars()) text = text.Replace(character, '_');
        return text;
    }
}
