using System.IO;
using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SoundViewer : IAssetViewer
{
    private const int WaveformBuckets = 640;

    private sealed record Prepared(string Path, float[] Peaks, double Seconds, string Summary);

    public bool CanShow(AssetRow row) => row.TypeName == "AudioClip";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var prepared = await Task.Run(() => Prepare(context));
        return prepared.IsOk
            ? Result<FrameworkElement>.Ok(new SoundPlayerPanel(prepared.Value!.Path, prepared.Value.Peaks, prepared.Value.Seconds, prepared.Value.Summary))
            : Result<FrameworkElement>.Fail(prepared.Error!);
    }

    private static Result<Prepared> Prepare(AssetViewContext context)
    {
        var info = AudioClipReader.Read(context.Row.Serialized, context.Row.Object);
        if (!info.IsOk) return Result<Prepared>.Fail(info.Error!);
        var wave = AudioClipReader.ToWave(info.Value!, context.Catalog.Streams);
        if (!wave.IsOk) return Result<Prepared>.Fail(wave.Error!);
        var peaks = AudioWaveform.FromWave(wave.Value!, WaveformBuckets);
        if (!peaks.IsOk) return Result<Prepared>.Fail(peaks.Error!);
        var written = WritePreview(wave.Value!);
        if (!written.IsOk) return Result<Prepared>.Fail(written.Error!);
        var clip = info.Value!;
        string summary = $"{clip.Name}   {clip.Channels} ch   {clip.Frequency} hz   {clip.BitsPerSample} bit";
        return Result<Prepared>.Ok(new Prepared(written.Value!, peaks.Value!, clip.Length, summary));
    }

    private static Result<string> WritePreview(byte[] wav)
    {
        string folder = Path.Combine(Path.GetTempPath(), "CPPSpy", "sound");
        string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, wav);
            return Result<string>.Ok(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<string>.Fail("cannot write the preview file");
        }
    }
}
