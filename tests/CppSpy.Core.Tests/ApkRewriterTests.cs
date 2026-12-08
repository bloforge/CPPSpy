using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class ApkRewriterTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-apk-" + Guid.NewGuid().ToString("N"));

    public ApkRewriterTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static void Le(List<byte> bytes, long value, int width)
    {
        for (int i = 0; i < width; i++) bytes.Add((byte)(value >> (8 * i)));
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte item in data)
        {
            crc ^= item;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(data);
        return output.ToArray();
    }

    private static byte[] Zip(params (string Name, byte[] Data, bool Deflated)[] files)
    {
        var output = new List<byte>();
        var central = new List<byte>();
        foreach (var (name, data, deflated) in files)
        {
            byte[] nameBytes = Encoding.ASCII.GetBytes(name);
            byte[] packed = deflated ? Deflate(data) : data;
            int method = deflated ? 8 : 0;
            uint crc = Crc(data);
            long offset = output.Count;
            Le(output, 0x04034B50, 4);
            Le(output, 20, 2);
            Le(output, 0, 2);
            Le(output, method, 2);
            Le(output, 0, 4);
            Le(output, crc, 4);
            Le(output, packed.Length, 4);
            Le(output, data.Length, 4);
            Le(output, nameBytes.Length, 2);
            Le(output, 0, 2);
            output.AddRange(nameBytes);
            output.AddRange(packed);

            Le(central, 0x02014B50, 4);
            Le(central, 20, 2);
            Le(central, 20, 2);
            Le(central, 0, 2);
            Le(central, method, 2);
            Le(central, 0, 4);
            Le(central, crc, 4);
            Le(central, packed.Length, 4);
            Le(central, data.Length, 4);
            Le(central, nameBytes.Length, 2);
            Le(central, 0, 2);
            Le(central, 0, 2);
            Le(central, 0, 2);
            Le(central, 0, 2);
            Le(central, 0, 4);
            Le(central, offset, 4);
            central.AddRange(nameBytes);
        }
        long directoryOffset = output.Count;
        output.AddRange(central);
        Le(output, 0x06054B50, 4);
        Le(output, 0, 4);
        Le(output, files.Length, 2);
        Le(output, files.Length, 2);
        Le(output, central.Count, 4);
        Le(output, directoryOffset, 4);
        Le(output, 0, 2);
        return output.ToArray();
    }

    private static byte[] Package() => Zip(
        ("META-INF/MANIFEST.MF", Bytes("Manifest-Version: 1.0\r\n"), false),
        ("META-INF/CERT.SF", Bytes("signature file"), false),
        ("META-INF/CERT.RSA", Bytes("signature block"), false),
        ("AndroidManifest.xml", Bytes("manifest bytes manifest bytes"), true),
        ("assets/bin/Data/level0", Bytes("0123456789"), false),
        ("lib/arm64-v8a/libil2cpp.so", Enumerable.Range(0, 30).Select(i => (byte)i).ToArray(), false),
        ("resources.arsc", Bytes("resource table resource table resource table"), true));

    private static List<(string Name, int Method, uint Crc, int Data)> Locals(byte[] zip)
    {
        var list = new List<(string, int, uint, int)>();
        int at = 0;
        while (at + 30 <= zip.Length && BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at)) == 0x04034B50)
        {
            int method = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at + 8));
            uint crc = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at + 14));
            int compressed = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at + 18));
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at + 26));
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at + 28));
            string name = Encoding.ASCII.GetString(zip, at + 30, nameLength);
            int data = at + 30 + nameLength + extraLength;
            list.Add((name, method, crc, data));
            at = data + compressed;
        }
        return list;
    }

    private string Output(string name) => Path.Combine(_folder, name);

    [Fact]
    public void SignatureFilesAndTheirSigningBlockAreDropped()
    {
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Package());

        var result = ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string>());

        Assert.True(result.IsOk, result.Error);
        using var zip = ZipFile.OpenRead(Output("new.apk"));
        Assert.Equal(new[] { "AndroidManifest.xml", "assets/bin/Data/level0", "lib/arm64-v8a/libil2cpp.so", "resources.arsc" }, zip.Entries.Select(entry => entry.FullName));
    }

    [Fact]
    public void ReplacedEntryHoldsTheNewBytesAsAStoredEntryWithItsCrc()
    {
        string source = Path.Combine(_folder, "game.apk");
        string replacement = Path.Combine(_folder, "level0.edited");
        File.WriteAllBytes(source, Package());
        File.WriteAllBytes(replacement, Bytes("123456789"));

        var result = ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string> { ["assets/bin/Data/level0"] = replacement });

        Assert.True(result.IsOk, result.Error);
        var bytes = File.ReadAllBytes(Output("new.apk"));
        var level = Locals(bytes).Single(entry => entry.Name == "assets/bin/Data/level0");
        Assert.Equal(0, level.Method);
        Assert.Equal(0xCBF43926u, level.Crc);
        Assert.Equal(Bytes("123456789"), bytes[level.Data..(level.Data + 9)]);
        using var zip = ZipFile.OpenRead(Output("new.apk"));
        using var reader = new StreamReader(zip.GetEntry("assets/bin/Data/level0")!.Open());
        Assert.Equal("123456789", reader.ReadToEnd());
    }

    [Fact]
    public void StoredEntriesStartOnAWordBoundaryAndSharedLibrariesOn16KbPages()
    {
        string source = Path.Combine(_folder, "game.apk");
        string replacement = Path.Combine(_folder, "level0.edited");
        File.WriteAllBytes(source, Package());
        File.WriteAllBytes(replacement, Bytes("a replacement that is longer than the original"));

        ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string> { ["assets/bin/Data/level0"] = replacement });

        var entries = Locals(File.ReadAllBytes(Output("new.apk")));
        foreach (var entry in entries.Where(entry => entry.Method == 0))
            Assert.Equal(0, entry.Data % 4);
        Assert.Equal(0, entries.Single(entry => entry.Name.EndsWith(".so", StringComparison.Ordinal)).Data % 16384);
    }

    [Fact]
    public void DeflatedEntriesAreCopiedWithoutChange()
    {
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Package());

        ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string>());

        using var zip = ZipFile.OpenRead(Output("new.apk"));
        using var reader = new StreamReader(zip.GetEntry("resources.arsc")!.Open());
        Assert.Equal("resource table resource table resource table", reader.ReadToEnd());
    }

    [Fact]
    public void ReplacingAFileThatIsNotInThePackageIsRefused()
    {
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Package());

        var result = ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string> { ["missing.bin"] = source });

        Assert.False(result.IsOk);
        Assert.False(File.Exists(Output("new.apk")));
    }

    [Fact]
    public void WritingOverTheSourcePackageIsRefused()
    {
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Package());

        var result = ApkRewriter.Write(source, source, new Dictionary<string, string>());

        Assert.False(result.IsOk);
    }

    [Fact]
    public void SaveAsArchiveReplacesTheEditedFileInThePackage()
    {
        byte[] serialized = BuildSerialized(17, [(49, false)], [(1, 0, new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray())]);
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Zip(("META-INF/CERT.SF", Bytes("sig"), false), ("level0", serialized, false)));
        var catalog = AssetCatalog.Load([("level0", serialized)]);
        var row = catalog.Rows.Single();
        var session = new AssetEditSession();
        session.Stage(row, AssetEditSession.EncodeText(row, Bytes("hello world")).Value!);

        var saved = session.SaveAsArchive(catalog.Bundles, catalog.Streams, source, Output("new.apk"));

        Assert.True(saved.IsOk, saved.Error);
        using var zip = ZipFile.OpenRead(Output("new.apk"));
        Assert.Equal(new[] { "level0" }, zip.Entries.Select(entry => entry.FullName));
        using var stream = new MemoryStream();
        zip.GetEntry("level0")!.Open().CopyTo(stream);
        var reopened = SerializedFile.Open(stream.ToArray()).Value!;
        Assert.Equal(Bytes("hello world"), reopened.TextAssetBytes(reopened.Objects[0]).Value);
    }

    [Fact]
    public void ReplacedSoundIsAppendedToItsResourceFileAndReadsBack()
    {
        byte[] clip = Writer_Clip("res.resource");
        byte[] level = BuildSerialized(17, [(83, false)], [(1, 0, clip)]);
        byte[] stream = Enumerable.Range(0, 40).Select(i => (byte)i).ToArray();
        byte[] pcmData = [1, 0, 2, 0, 3, 0, 4, 0];
        var wavData = new List<byte>(Bytes("RIFF\0\0\0\0WAVEfmt "));
        wavData.AddRange(new byte[] { 16, 0, 0, 0, 1, 0, 2, 0, 0x22, 0x56, 0, 0, 0x88, 0x58, 1, 0, 4, 0, 16, 0, (byte)'d', (byte)'a', (byte)'t', (byte)'a', 8, 0, 0, 0 });
        wavData.AddRange(pcmData);
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Zip(("level0", level, false), ("res.resource", stream, false)));
        var catalog = AssetCatalog.Load([("level0", level), ("res.resource", stream)]);
        var row = catalog.Rows.Single(r => r.TypeName == "AudioClip");
        var session = new AssetEditSession();

        var staged = session.StageSound(row, wavData.ToArray(), catalog.Streams);
        Assert.True(staged.IsOk, staged.Error);
        var saved = session.SaveAsArchive(catalog.Bundles, catalog.Streams, source, Output("new.apk"));

        Assert.True(saved.IsOk, saved.Error);
        using var zip = ZipFile.OpenRead(Output("new.apk"));
        byte[] newLevel = ReadEntry(zip, "level0");
        byte[] newStream = ReadEntry(zip, "res.resource");
        Assert.Equal(stream, newStream[..stream.Length]);
        var file = SerializedFile.Open(newLevel).Value!;
        var info = AudioClipReader.Read(file, file.Objects[0]).Value!;
        Assert.Equal("res.resource", info.Source);
        Assert.Equal(48, info.Offset);
        Assert.Equal(newStream.Length - 48, info.Size);
        Assert.Equal(pcmData, Fsb5.Parse(newStream[48..]).Value!.Samples[0].Data);
        var streams = new Dictionary<string, StreamSource> { ["res.resource"] = StreamSource.FromBytes("res.resource", newStream) };
        var wav = AudioClipReader.ToWave(info, streams);
        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(pcmData, wav.Value![44..]);
    }

    private static byte[] Writer_Clip(string source) =>
        new Writer().Prefixed("clip").I32(0).I32(1).I32(44100).I32(16).U32(BitConverter.SingleToUInt32Bits(0f)).Byte(0).Pad4()
            .I32(0).Byte(0).Byte(0).Byte(0).Pad4()
            .Prefixed(source).I64(0).I64(0).I32(1).ToArray();

    private static byte[] ReadEntry(ZipArchive zip, string name)
    {
        using var stream = new MemoryStream();
        zip.GetEntry(name)!.Open().CopyTo(stream);
        return stream.ToArray();
    }

    [Fact]
    public void FileThatIsNotAZipIsRefused()
    {
        string source = Path.Combine(_folder, "notes.txt");
        File.WriteAllBytes(source, Bytes("this is not a zip file at all"));

        var result = ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string>());

        Assert.False(result.IsOk);
    }

    [Fact]
    public void CancelledSaveFailsAndLeavesNoPackage()
    {
        string source = Path.Combine(_folder, "game.apk");
        File.WriteAllBytes(source, Package());
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var result = ApkRewriter.Write(source, Output("new.apk"), new Dictionary<string, string>(), cancel.Token);

        Assert.False(result.IsOk);
        Assert.Equal("cancelled", result.Error);
        Assert.False(File.Exists(Output("new.apk")));
    }
}
