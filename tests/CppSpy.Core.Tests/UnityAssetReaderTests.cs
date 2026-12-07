using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class UnityAssetReaderTests
{
    private sealed class Writer
    {
        private readonly MemoryStream _stream = new();

        public long Length => _stream.Length;

        public Writer U16(ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, value);
            _stream.Write(bytes);
            return this;
        }

        public Writer U32(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
            _stream.Write(bytes);
            return this;
        }

        public Writer I32(int value) => U32((uint)value);

        public Writer I64(long value)
        {
            Span<byte> bytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, value);
            _stream.Write(bytes);
            return this;
        }

        public Writer Byte(byte value)
        {
            _stream.WriteByte(value);
            return this;
        }

        public Writer Zeros(int count)
        {
            _stream.Write(new byte[count]);
            return this;
        }

        public Writer Str(string text)
        {
            _stream.Write(Encoding.UTF8.GetBytes(text));
            _stream.WriteByte(0);
            return this;
        }

        public Writer Prefixed(string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            I32(bytes.Length);
            _stream.Write(bytes);
            return Pad4();
        }

        public Writer Raw(byte[] bytes)
        {
            _stream.Write(bytes);
            return this;
        }

        public Writer Pad4()
        {
            while (_stream.Length % 4 != 0) _stream.WriteByte(0);
            return this;
        }

        public Writer Pad16()
        {
            while (_stream.Length % 16 != 0) _stream.WriteByte(0);
            return this;
        }

        public byte[] ToArray() => _stream.ToArray();
    }

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Lz4Literal(byte[] bytes)
    {
        var output = new List<byte>();
        int count = bytes.Length;
        if (count < 15) output.Add((byte)(count << 4));
        else
        {
            output.Add(0xF0);
            int rest = count - 15;
            while (rest >= 255)
            {
                output.Add(255);
                rest -= 255;
            }
            output.Add((byte)rest);
        }
        output.AddRange(bytes);
        return output.ToArray();
    }

    [Fact]
    public void Lz4LiteralOnlyBlockIsCopied() =>
        Assert.Equal("hello"u8.ToArray(), Lz4Decoder.Decompress(new byte[] { 0x50, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o' }, 5));

    [Fact]
    public void Lz4MatchCopiesWithOverlap() =>
        Assert.Equal("abcabcabcabc"u8.ToArray(), Lz4Decoder.Decompress(new byte[] { 0x35, (byte)'a', (byte)'b', (byte)'c', 0x03, 0x00, 0x00 }, 12));

    [Fact]
    public void Lz4ExtendedMatchLength() =>
        Assert.Equal(Enumerable.Repeat((byte)'a', 25).ToArray(), Lz4Decoder.Decompress(new byte[] { 0x1F, (byte)'a', 0x01, 0x00, 0x05, 0x00 }, 25));

    [Fact]
    public void Lz4ExtendedLiteralLength()
    {
        byte[] text = Enumerable.Range(0, 20).Select(i => (byte)('A' + i)).ToArray();
        byte[] input = [0xF0, 0x05, .. text];
        Assert.Equal(text, Lz4Decoder.Decompress(input, 20));
    }

    [Fact]
    public void Lz4OffsetBeforeOutputIsRejected() =>
        Assert.Throws<AssetFormatException>(() => Lz4Decoder.Decompress(new byte[] { 0x11, (byte)'a', 0x05, 0x00 }, 2));

    [Fact]
    public void Lz4TruncatedLengthIsRejected() =>
        Assert.Throws<AssetFormatException>(() => Lz4Decoder.Decompress(new byte[] { 0xF0 }, 20));

    [Fact]
    public void Lz4WrongDeclaredSizeIsRejected() =>
        Assert.Throws<AssetFormatException>(() => Lz4Decoder.Decompress(new byte[] { 0x50, (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o' }, 6));

    [Fact]
    public void UncompressedBundleExposesEntries()
    {
        byte[] data = Bytes("ABCDEFGH0123456789ab");
        byte[] info = new Writer().Zeros(16).I32(1).U32(20).U32(20).U16(0).I32(2)
            .I64(0).I64(8).U32(4).Str("a.bin")
            .I64(8).I64(12).U32(4).Str("b.txt").ToArray();
        byte[] file = new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)info.Length).U32(0x40).Pad16().Raw(info).Raw(data).ToArray();

        var bundle = UnityBundle.Open(file);

        Assert.True(bundle.IsOk);
        Assert.Equal("UnityFS", bundle.Value!.Signature);
        Assert.Equal(new[] { "a.bin", "b.txt" }, bundle.Value.Entries.Select(e => e.Name));
        Assert.Equal("ABCDEFGH"u8.ToArray(), bundle.Value.Read(0).Value);
        Assert.Equal("0123456789ab"u8.ToArray(), bundle.Value.Read(1).Value);
        Assert.False(bundle.Value.Read(2).IsOk);
    }

    [Fact]
    public void Lz4BundleBlockAndInfoAreDecoded()
    {
        byte[] payload = Lz4Literal(Bytes("hello"));
        byte[] rawInfo = new Writer().Zeros(16).I32(1).U32(5).U32((uint)payload.Length).U16(2).I32(1)
            .I64(0).I64(5).U32(4).Str("x.txt").ToArray();
        byte[] info = Lz4Literal(rawInfo);
        byte[] file = new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)rawInfo.Length).U32(0x42).Pad16().Raw(info).Raw(payload).ToArray();

        var bundle = UnityBundle.Open(file);

        Assert.True(bundle.IsOk);
        Assert.Equal("x.txt", bundle.Value!.Entries[0].Name);
        Assert.Equal("hello"u8.ToArray(), bundle.Value.Read(0).Value);
    }

    [Fact]
    public void LzmaBundleIsRefusedWithAMessage()
    {
        byte[] info = new Writer().Zeros(16).I32(1).U32(5).U32(5).U16(1).I32(0).ToArray();
        byte[] file = new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)info.Length).U32(0x41).Pad16().Raw(info).Raw(new byte[5]).ToArray();

        var bundle = UnityBundle.Open(file);

        Assert.False(bundle.IsOk);
        Assert.Contains("lzma", bundle.Error);
    }

    [Fact]
    public void TruncatedBundleIsRefused()
    {
        byte[] info = new Writer().Zeros(16).I32(1).U32(20).U32(20).U16(0).I32(1).I64(0).I64(20).U32(4).Str("a.bin").ToArray();
        byte[] file = new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)info.Length).U32(0x40).Pad16().Raw(info).Raw(new byte[20]).ToArray();
        byte[] cut = file[..(file.Length - 8)];

        Assert.False(UnityBundle.Open(cut).IsOk);
        Assert.False(UnityBundle.Open(file[..10]).IsOk);
    }

    [Fact]
    public void BundleEntryPastDataIsRefused()
    {
        byte[] info = new Writer().Zeros(16).I32(1).U32(4).U32(4).U16(0).I32(1).I64(0).I64(999).U32(4).Str("big.bin").ToArray();
        byte[] file = new Writer().Str("UnityFS").U32(7).Str("5.x.x").Str("2020.3.0f1").I64(0)
            .U32((uint)info.Length).U32((uint)info.Length).U32(0x40).Pad16().Raw(info).Raw(new byte[4]).ToArray();

        Assert.False(UnityBundle.Open(file).IsOk);
    }

    private static byte[] BuildSerialized(uint version, IReadOnlyList<(int ClassId, bool HasScriptHash)> types,
        IReadOnlyList<(long PathId, int TypeIndex, byte[] Payload)> objects)
    {
        var meta = new Writer().Str("2020.3.0f1").U32(0).Byte(0).I32(types.Count);
        foreach (var type in types)
        {
            meta.I32(type.ClassId).Byte(0).U16(0xFFFF);
            if (type.HasScriptHash) meta.Zeros(16);
            meta.Zeros(16);
        }
        meta.I32(objects.Count).Pad4();
        var data = new Writer();
        foreach (var (pathId, typeIndex, payload) in objects)
        {
            data.Pad4();
            long offset = data.Length;
            data.Raw(payload);
            meta.Pad4().I64(pathId).U32((uint)offset).U32((uint)payload.Length).I32(typeIndex);
        }
        meta.I32(0).I32(0).Str("");
        byte[] metadata = meta.ToArray();
        byte[] objectData = data.ToArray();
        long dataOffset = (20 + metadata.Length + 3) & ~3L;
        long fileSize = dataOffset + objectData.Length;

        return new Writer().U32((uint)metadata.Length).U32((uint)fileSize).U32(version).U32((uint)dataOffset).Byte(1).Zeros(3)
            .Raw(metadata).Pad4().Raw(objectData).ToArray();
    }

    [Fact]
    public void TextAssetBytesComeOutOfASerializedFile()
    {
        byte[] payload = new Writer().Prefixed("hi").Prefixed("").I32(3).Raw(Bytes("xyz")).Pad4().ToArray();
        byte[] file = BuildSerialized(17, [(49, false)], [(1, 0, payload)]);

        var opened = SerializedFile.Open(file);

        Assert.True(opened.IsOk);
        var serialized = opened.Value!;
        Assert.Equal(17u, serialized.Version);
        Assert.Equal("2020.3.0f1", serialized.UnityVersion);
        var obj = Assert.Single(serialized.Objects);
        Assert.Equal(49, obj.ClassId);
        Assert.Equal("TextAsset", SerializedFile.ClassName(obj.ClassId));
        Assert.Equal(Bytes("xyz"), serialized.TextAssetBytes(obj).Value);
    }

    [Fact]
    public void MonoBehaviourResolvesItsScriptThroughTheMonoScript()
    {
        byte[] script = new Writer().Prefixed("Foo").I32(0).Zeros(16)
            .Prefixed("Player").Prefixed("Game.Core").Prefixed("Assembly-CSharp.dll").ToArray();
        byte[] behaviour = new Writer().I32(0).I64(5).Byte(1).Pad4().I32(0).I64(2).Prefixed("Foo").Raw(Bytes("PAY!")).ToArray();
        byte[] file = BuildSerialized(17, [(114, true), (115, false)], [(1, 0, behaviour), (2, 1, script)]);

        var serialized = SerializedFile.Open(file).Value!;
        var behaviourObject = serialized.Objects.Single(o => o.ClassId == 114);
        var info = serialized.MonoBehaviour(behaviourObject).Value!;

        Assert.Equal("Player", info.Script!.ClassName);
        Assert.Equal("Game.Core", info.Script.Namespace);
        Assert.Equal("Assembly-CSharp.dll", info.Script.AssemblyName);
        Assert.Equal(Bytes("PAY!"), info.Payload);
        Assert.Equal(2L, info.ScriptRef!.PathId);
    }

    [Fact]
    public void TruncatedSerializedFileIsRefused()
    {
        byte[] payload = new Writer().Prefixed("hi").Prefixed("").I32(3).Raw(Bytes("xyz")).Pad4().ToArray();
        byte[] file = BuildSerialized(17, [(49, false)], [(1, 0, payload)]);

        Assert.False(SerializedFile.Open(file[..(file.Length - 8)]).IsOk);
        Assert.False(SerializedFile.Open(file[..24]).IsOk);
        Assert.False(SerializedFile.Open(new byte[] { 0, 0, 0, 0 }).IsOk);
    }

    [Fact]
    public void UnsupportedSerializedVersionIsRefused()
    {
        byte[] payload = new Writer().Prefixed("hi").Prefixed("").I32(0).ToArray();
        byte[] file = BuildSerialized(16, [(49, false)], [(1, 0, payload)]);

        Assert.False(SerializedFile.Open(file).IsOk);
    }
}
