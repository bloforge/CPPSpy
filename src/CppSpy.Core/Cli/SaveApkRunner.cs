using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Cli;

public static class SaveApkRunner
{
    public static int Run(SaveApkOptions options, TextWriter output, TextWriter error)
    {
        var key = ApkSigningKey.LoadOrCreate(ApkSigningKey.DefaultFolder);
        if (!key.IsOk)
        {
            error.WriteLine(key.Error);
            return 1;
        }
        using var signing = key.Value!;
        byte[]? library, metadata;
        try
        {
            library = options.Library is null ? null : File.ReadAllBytes(options.Library);
            metadata = options.Metadata is null ? null : File.ReadAllBytes(options.Metadata);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"cannot read a replacement file: {exception.Message}");
            return 1;
        }
        var saved = ApkSaver.Save(options.Input, options.Output, new ApkChanges(library, metadata), signing);
        if (!saved.IsOk)
        {
            error.WriteLine(saved.Error);
            return 1;
        }
        output.WriteLine($"saved {PathDisplay.Mask(options.Output)} ({saved.Value} bytes), signatures v1, v2 and v3 verified");
        return 0;
    }
}
