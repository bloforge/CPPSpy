using CppSpy.Core;

namespace CppSpy.Core.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private static readonly byte[] Old = { 1, 2, 3, 4 };

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-atomic-" + Guid.NewGuid().ToString("N"));

    public AtomicFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        foreach (string file in Directory.GetFiles(_folder))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_folder, recursive: true);
    }

    private string Target()
    {
        string path = Path.Combine(_folder, "game.so");
        File.WriteAllBytes(path, Old);
        return path;
    }

    [Fact]
    public void TheNewBytesReplaceTheFileAndNoTemporaryFileIsLeft()
    {
        string path = Target();

        AtomicFile.Write(path, stream => stream.Write(new byte[] { 9, 8 }));

        Assert.Equal(new byte[] { 9, 8 }, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void AWriteThatFailsKeepsTheOldFileAndLeavesNoTemporaryFile()
    {
        string path = Target();

        var exception = Record.Exception(() => AtomicFile.Write(path, stream =>
        {
            stream.Write(new byte[] { 7, 7 });
            throw new IOException("disk full");
        }));

        Assert.IsType<IOException>(exception);
        Assert.Equal(Old, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void AReadOnlyTargetIsRefusedAndKeepsItsBytes()
    {
        string path = Target();
        File.SetAttributes(path, FileAttributes.ReadOnly);

        var exception = Record.Exception(() => AtomicFile.Write(path, stream => stream.Write(new byte[] { 5 })));

        Assert.True(exception is IOException or UnauthorizedAccessException, exception?.GetType().Name);
        Assert.Equal(Old, File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void AMissingFolderIsRefused()
    {
        string path = Path.Combine(_folder, "missing", "game.so");

        Assert.IsAssignableFrom<IOException>(Record.Exception(() => AtomicFile.Write(path, stream => stream.Write(new byte[] { 1 }))));
        Assert.Empty(Directory.GetFiles(_folder));
    }
}
