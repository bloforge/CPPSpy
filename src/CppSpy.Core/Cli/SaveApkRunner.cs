using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Cli;

public static class SaveApkRunner
{
    public static int Run(SaveApkOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        var library = ReadReplacement(options.Library);
        if (!library.IsOk)
        {
            error.WriteLine(library.Error);
            return 1;
        }
        var metadata = ReadReplacement(options.Metadata);
        if (!metadata.IsOk)
        {
            error.WriteLine(metadata.Error);
            return 1;
        }
        var key = ApkSigningKey.LoadOrCreate(ApkSigningKey.DefaultFolder);
        if (!key.IsOk)
        {
            error.WriteLine(key.Error);
            return 1;
        }
        using var signing = key.Value!;
        var saved = ApkSaver.Save(options.Input, options.Output, new ApkChanges(library.Value, metadata.Value), signing, cancellationToken);
        if (!saved.IsOk)
        {
            error.WriteLine(saved.Error);
            return 1;
        }
        output.WriteLine($"saved {PathDisplay.Mask(options.Output)} ({saved.Value} bytes), signatures v1, v2 and v3 verified");
        return 0;
    }

    private static Result<byte[]?> ReadReplacement(string? path)
    {
        if (path is null) return Result<byte[]?>.Ok(null);
        try
        {
            return Result<byte[]?>.Ok(File.ReadAllBytes(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<byte[]?>.Fail($"cannot read {PathDisplay.Mask(path)}: {exception.Message}");
        }
    }
}
