using System.Buffers.Binary;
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

    private static byte[] Write(UnityBundle bundle, Dictionary<int, byte[]> replacements)
    {
        using var stream = new MemoryStream();
        var result = BundleWriter.WriteTo(bundle, replacements, stream, new MemoryStream());
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(stream.Length, result.Value);
        return stream.ToArray();
    }

    [Fact]
    public void TotalSizeInTheHeaderIsTheLengthOfTheFile()
    {
        var output = Write(UnityBundle.Open(BuildTwoEntries()).Value!, new Dictionary<int, byte[]> { [1] = Bytes("xy") });

        int at = 8 + 4 + "5.x.x".Length + 1 + "2020.3.0f1".Length + 1;
        Assert.Equal(output.Length, BinaryPrimitives.ReadInt64BigEndian(output.AsSpan(at)));
    }

    [Fact]
    public void RewrittenBundleReadsBackTheEntries()
    {
        var output = Write(UnityBundle.Open(BuildTwoEntries()).Value!, new Dictionary<int, byte[]> { [1] = Bytes("xy") });

        var reopened = UnityBundle.Open(output);

        Assert.True(reopened.IsOk, reopened.Error);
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

        var reopened = UnityBundle.Open(Write(bundle, new Dictionary<int, byte[]>())).Value!;

        Assert.Equal(bundle.Read(0).Value, reopened.Read(0).Value);
        Assert.Equal(bundle.Read(1).Value, reopened.Read(1).Value);
    }

    [Fact]
    public void LargeEntriesSpanManyBlocksAndStillReadBack()
    {
        var big = new byte[3 * 1024 * 1024 + 17];
        for (int i = 0; i < big.Length; i++) big[i] = (byte)(i % 251 == 0 ? 7 : i % 13);
        var source = UnityBundle.Open(BuildTwoEntries()).Value!;
        var replacements = new Dictionary<int, byte[]> { [0] = big };

        var output = Write(source, replacements);

        var reopened = UnityBundle.Open(output).Value!;
        Assert.Equal(big.Length, reopened.Entries[0].Size);
        Assert.Equal(big, reopened.Read(0).Value);
        Assert.Equal(Bytes("0123"), reopened.Read(1).Value);
        Assert.True(output.Length < big.Length, "repetitive data should be stored in fewer bytes than its size");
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
        using var stream = new MemoryStream();

        var result = BundleWriter.WriteTo(UnityBundle.Open(BuildTwoEntries()).Value!, new Dictionary<int, byte[]> { [5] = Bytes("x") }, stream, new MemoryStream());

        Assert.False(result.IsOk);
    }
}
