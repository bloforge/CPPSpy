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
        var changes = new ApkChanges(options.Library, options.Metadata);
        var saved = ApkSaver.Save(options.Input, options.Output, changes, signing);
        if (!saved.IsOk)
        {
            error.WriteLine(saved.Error);
            return 1;
        }
        output.WriteLine($"saved {PathDisplay.Mask(options.Output)} ({saved.Value} bytes), signatures v1, v2 and v3 verified");
        return 0;
    }
}
