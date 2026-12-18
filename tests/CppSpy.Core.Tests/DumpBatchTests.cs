using CppSpy.Core.Cli;

namespace CppSpy.Core.Tests;

public sealed class DumpBatchTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-batch-" + Guid.NewGuid().ToString("N"));

    public DumpBatchTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void InputsKeepOnlySupportedFilesInNameOrder()
    {
        foreach (string name in new[] { "c.aab", "B.SO", "a.apk", "notes.txt", "d.xapk" }) File.WriteAllText(Path.Combine(_folder, name), "");
        Directory.CreateDirectory(Path.Combine(_folder, "nested.apk"));

        var inputs = DumpBatch.Inputs(_folder).Select(Path.GetFileName);

        Assert.Equal(["a.apk", "B.SO", "c.aab", "d.xapk"], inputs);
    }

    [Fact]
    public async Task FolderWithNoSupportedFilesFails()
    {
        File.WriteAllText(Path.Combine(_folder, "readme.md"), "");
        var error = new StringWriter();

        int code = await DumpBatch.RunAsync(new DumpOptions(_folder, null, Path.Combine(_folder, "out"), ["cs"], false), TextWriter.Null, error);

        Assert.Equal(1, code);
        Assert.Contains("no apk, aab, xapk or so files", error.ToString());
    }

    [Fact]
    public async Task FolderInputRejectsMetadata()
    {
        var error = new StringWriter();

        int code = await DumpBatch.RunAsync(new DumpOptions(_folder, "meta.dat", Path.Combine(_folder, "out"), ["cs"], false), TextWriter.Null, error);

        Assert.Equal(1, code);
        Assert.Equal("--metadata cannot be used with a folder input" + Environment.NewLine, error.ToString());
    }
}
