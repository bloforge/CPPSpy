using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class BundleWriterTests
{
    private static void Be(List<byte> bytes, long value, int width)
    {
        for (int i = width - 1; i >= 0; i--) bytes.Add((byte)(value >> (i * 8)));
    }

    private static byte[] Text(string text) => Bytes(text + "\0");

    private static byte[] BuildTwoEntries()
    {
        byte[] data = Bytes("ABCDEFGH0123");
        var info = new List<byte>();
        info.AddRange(new byte[16]);
        Be(info, 1, 4);
        Be(info, 12, 4);
        Be(info, 12, 4);
        Be(info, 0, 2);
        Be(info, 2, 4);
        Be(info, 0, 8);
        Be(info, 8, 8);
        Be(info, 4, 4);
        info.AddRange(Text("a.bin"));
        Be(info, 8, 8);
        Be(info, 4, 8);
        Be(info, 4, 4);
        info.AddRange(Text("b.txt"));
        var file = new List<byte>();
        file.AddRange(Bytes("UnityFS\0"));
        Be(file, 7, 4);
        file.AddRange(Text("5.x.x"));
        file.AddRange(Text("2020.3.0f1"));
        Be(file, 0, 8);
        Be(file, info.Count, 4);
        Be(file, info.Count, 4);
        Be(file, 0x80, 4);
        while (file.Count % 16 != 0) file.Add(0);
        file.AddRange(data);
        file.AddRange(info);
        return file.ToArray();
    }

    [Fact]
    public void ChangedEntryIsRewrittenWithItsBlockAndDirectoryUpdated()
    {
        var expected = new List<byte>();
        expected.AddRange(Bytes("UnityFS\0"));
        Be(expected, 7, 4);
        expected.AddRange(Text("5.x.x"));
        expected.AddRange(Text("2020.3.0f1"));
        Be(expected, 160, 8);
        Be(expected, 86, 4);
        Be(expected, 86, 4);
        Be(expected, 0x40, 4);
        while (expected.Count < 64) expected.Add(0);
        var info = new List<byte>();
        info.AddRange(new byte[16]);
        Be(info, 1, 4);
        Be(info, 10, 4);
        Be(info, 10, 4);
        Be(info, 0, 2);
        Be(info, 2, 4);
        Be(info, 0, 8);
        Be(info, 8, 8);
        Be(info, 4, 4);
        info.AddRange(Text("a.bin"));
        Be(info, 8, 8);
        Be(info, 2, 8);
        Be(info, 4, 4);
        info.AddRange(Text("b.txt"));
        expected.AddRange(info);
        expected.AddRange(Bytes("ABCDEFGHxy"));

        var result = BundleWriter.Replace(UnityBundle.Open(BuildTwoEntries()).Value!, new Dictionary<int, byte[]> { [1] = Bytes("xy") });

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(expected.Count, result.Value!.Length);
        Assert.Equal(expected.ToArray(), result.Value);
    }

    [Fact]
    public void RewrittenBundleReadsBackTheEntries()
    {
        var result = BundleWriter.Replace(UnityBundle.Open(BuildTwoEntries()).Value!, new Dictionary<int, byte[]> { [1] = Bytes("xy") });

        var reopened = UnityBundle.Open(result.Value!);

        Assert.True(reopened.IsOk);
        Assert.Equal("5.x.x", reopened.Value!.PlayerVersion);
        Assert.Equal("2020.3.0f1", reopened.Value.EngineVersion);
        Assert.Equal(new[] { "a.bin", "b.txt" }, reopened.Value.Entries.Select(e => e.Name));
        Assert.Equal(Bytes("ABCDEFGH"), reopened.Value.Read(0).Value);
        Assert.Equal(Bytes("xy"), reopened.Value.Read(1).Value);
    }

    [Fact]
    public void UnchangedEntriesAreCopiedAsTheyWere()
    {
        var bundle = UnityBundle.Open(BuildTwoEntries()).Value!;

        var result = BundleWriter.Replace(bundle, new Dictionary<int, byte[]>());

        var reopened = UnityBundle.Open(result.Value!).Value!;
        Assert.Equal(bundle.Read(0).Value, reopened.Read(0).Value);
        Assert.Equal(bundle.Read(1).Value, reopened.Read(1).Value);
    }

    [Fact]
    public void PartOfAnEntryIsRead()
    {
        var bundle = UnityBundle.Open(BuildTwoEntries()).Value!;

        Assert.Equal(Bytes("12"), bundle.ReadRange(1, 1, 2).Value);
        Assert.False(bundle.ReadRange(1, 3, 2).IsOk);
    }

    [Theory]
    [InlineData("assets/bin/Data/sharedassets0.assets.resS", true)]
    [InlineData("assets/bin/Data/sharedassets0.resource", true)]
    [InlineData("assets/bin/Data/sharedassets0.assets", false)]
    public void StreamFilesAreRecognised(string name, bool expected) => Assert.Equal(expected, AssetCatalog.IsStreamName(name));

    [Fact]
    public void EntryIndexOutOfRangeIsRefused()
    {
        var result = BundleWriter.Replace(UnityBundle.Open(BuildTwoEntries()).Value!, new Dictionary<int, byte[]> { [5] = Bytes("x") });

        Assert.False(result.IsOk);
    }
}
