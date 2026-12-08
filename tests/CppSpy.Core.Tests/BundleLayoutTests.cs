using System.Buffers.Binary;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class BundleLayoutTests
{
    internal static byte[] Write(UnityBundle bundle, Dictionary<int, byte[]> replacements)
    {
        using var output = new MemoryStream();
        var result = BundleWriter.WriteTo(bundle, replacements, output, new MemoryStream());
        Assert.True(result.IsOk, result.Error);
        return output.ToArray();
    }

    private static void Be(List<byte> bytes, long value, int width)
    {
        for (int i = width - 1; i >= 0; i--) bytes.Add((byte)(value >> (i * 8)));
    }

    internal static byte[] SimpleBundle()
    {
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
        info.AddRange(Bytes("a.bin\0"));
        Be(info, 8, 8);
        Be(info, 4, 8);
        Be(info, 4, 4);
        info.AddRange(Bytes("b.txt\0"));
        var file = new List<byte>();
        file.AddRange(Bytes("UnityFS\0"));
        Be(file, 7, 4);
        file.AddRange(Bytes("5.x.x\0"));
        file.AddRange(Bytes("2020.3.0f1\0"));
        Be(file, 0, 8);
        Be(file, info.Count, 4);
        Be(file, info.Count, 4);
        Be(file, 0x80, 4);
        while (file.Count % 16 != 0) file.Add(0);
        file.AddRange(Bytes("ABCDEFGH0123"));
        file.AddRange(info);
        return file.ToArray();
    }

    private static byte[] LargeBundle()
    {
        var data = new byte[300_000];
        for (int i = 0; i < data.Length; i++) data[i] = (byte)(i % 97);
        return Write(UnityBundle.Open(SimpleBundle()).Value!, new Dictionary<int, byte[]> { [0] = data });
    }

    [Fact]
    public void HeaderUsesTheFlagsOfUnityDataBundles()
    {
        var output = Write(UnityBundle.Open(SimpleBundle()).Value!, new Dictionary<int, byte[]> { [1] = Bytes("xy") });

        int at = 8 + 4 + "5.x.x".Length + 1 + "2020.3.0f1".Length + 1 + 8 + 4 + 4;
        uint flags = BinaryPrimitives.ReadUInt32BigEndian(output.AsSpan(at));
        Assert.Equal(0x40u, flags & 0x40);
        Assert.Equal(0x200u, flags & 0x200);
        Assert.Equal(0u, flags & 0x80);
    }

    [Fact]
    public void BundleWithoutChangesIsWrittenTheSameWay()
    {
        var first = LargeBundle();

        var second = Write(UnityBundle.Open(first).Value!, []);

        Assert.Equal(first, second);
    }

    [Fact]
    public void ReplacedEntryKeepsItsNeighboursContent()
    {
        var replaced = new byte[300_000];
        var output = Write(UnityBundle.Open(LargeBundle()).Value!, new Dictionary<int, byte[]> { [0] = replaced });

        var reopened = UnityBundle.Open(output).Value!;
        Assert.Equal(replaced, reopened.Read(0).Value);
        Assert.Equal(Bytes("0123"), reopened.Read(1).Value);
    }

    [Fact]
    public void WriteFileLeavesOnlyTheBundleAndNeverOverwrites()
    {
        string folder = Path.Combine(Path.GetTempPath(), "cppspy-bundle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "out.unity3d");
            var replacements = new Dictionary<int, byte[]> { [1] = Bytes("xy") };

            var result = BundleWriter.WriteFile(UnityBundle.Open(SimpleBundle()).Value!, replacements, path);

            Assert.True(result.IsOk, result.Error);
            Assert.Equal(new[] { "out.unity3d" }, Directory.GetFiles(folder).Select(Path.GetFileName));
            Assert.Equal(result.Value, new FileInfo(path).Length);
            var again = BundleWriter.WriteFile(UnityBundle.Open(SimpleBundle()).Value!, replacements, path);
            Assert.False(again.IsOk);
            Assert.Equal(result.Value, new FileInfo(path).Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
