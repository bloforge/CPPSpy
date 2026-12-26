using System.IO.Compression;
using CppSpy.Core.Packages;

namespace CppSpy.Core.Tests;

public class NestedZipTests
{
    private static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(data);
            }
        return memory.ToArray();
    }

    private static byte[] Entry(byte[] zip, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        using var stream = archive.GetEntry(name)!.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    [Fact]
    public void ReplacesOneFileAndKeepsTheOthers()
    {
        byte[] zip = Zip(("a.txt", [1, 2]), ("b/c.bin", [3]));

        byte[] replaced = NestedZip.Replace(zip, new Dictionary<string, byte[]> { ["b/c.bin"] = [9, 9, 9] }).Unwrap();

        Assert.Equal(new byte[] { 1, 2 }, Entry(replaced, "a.txt"));
        Assert.Equal(new byte[] { 9, 9, 9 }, Entry(replaced, "b/c.bin"));
    }

    [Fact]
    public void AFileThatIsNotInTheZipFails() =>
        Assert.Equal("x.so is not in the zip", NestedZip.Replace(Zip(("a.txt", [1])), new Dictionary<string, byte[]> { ["x.so"] = [1] }).Error);

    [Fact]
    public void BytesThatAreNotAZipFail() =>
        Assert.False(NestedZip.Replace("not a zip"u8.ToArray(), new Dictionary<string, byte[]>()).IsOk);

    [Fact]
    public void EntryCommentsAreKept()
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("a.txt").Comment = "kept";
            zip.CreateEntry("b.txt");
        }

        byte[] replaced = NestedZip.Replace(memory.ToArray(), new Dictionary<string, byte[]> { ["b.txt"] = [1] }).Unwrap();

        using var archive = new ZipArchive(new MemoryStream(replaced), ZipArchiveMode.Read);
        Assert.Equal("kept", archive.GetEntry("a.txt")!.Comment);
    }
}
