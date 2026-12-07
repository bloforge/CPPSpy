using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class BundleExporterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cppspy-bundles-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static UnityBundle Open(string entryName, byte[] entry)
    {
        byte[] info = new Writer().Zeros(16).I32(1).U32((uint)entry.Length).U32((uint)entry.Length).U16(0).I32(1)
            .I64(0).I64(entry.Length).U32(4).Str(entryName).ToArray();
        byte[] file = new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)info.Length).U32(0x40).Pad16().Raw(info).Raw(entry).ToArray();
        return UnityBundle.Open(file).Value!;
    }

    [Fact]
    public void EveryEntryIsWrittenIntoItsBundleFolder()
    {
        var bundles = new[]
        {
            ("first.unity3d", Open("CAB-1", Bytes("ABCDEFGH"))),
            ("second.unity3d", Open("CAB-1", Bytes("0123"))),
        };

        var result = BundleExporter.ExportAll(bundles, _root);

        Assert.True(result.IsOk);
        Assert.Equal(2, result.Value);
        Assert.Equal(Bytes("ABCDEFGH"), File.ReadAllBytes(Path.Combine(_root, "first.unity3d", "CAB-1")));
        Assert.Equal(Bytes("0123"), File.ReadAllBytes(Path.Combine(_root, "second.unity3d", "CAB-1")));
    }

    [Fact]
    public void EntryNameCannotLeaveTheBundleFolder()
    {
        var bundles = new[] { ("data.unity3d", Open("../../evil.bin", Bytes("xyz"))) };

        var result = BundleExporter.ExportAll(bundles, _root);

        Assert.True(result.IsOk);
        Assert.Equal(Bytes("xyz"), File.ReadAllBytes(Path.Combine(_root, "data.unity3d", ".._.._evil.bin")));
        Assert.Single(Directory.GetFiles(Path.Combine(_root, "data.unity3d")));
    }
}
