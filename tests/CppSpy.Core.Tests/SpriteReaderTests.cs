using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class SpriteReaderTests
{
    [Fact]
    public void ReadsTheHeaderAndTextureRectOfAPackedSprite()
    {
        var bytes = new SpriteBytes().Name("box").Body().ToArray();

        var result = SpriteReader.Read(bytes, "2021.3.45f2", false);

        Assert.True(result.IsOk, result.Error);
        var sprite = result.Value!;
        Assert.Equal("box", sprite.Name);
        Assert.Equal((2f, 0f, 2f, 2f), sprite.Rect);
        Assert.Equal((2f, 0f, 2f, 2f), sprite.TextureRect);
        Assert.Equal(100f, sprite.PixelsToUnits);
        Assert.Equal((0.5f, 0.5f), sprite.Pivot);
        Assert.Equal(new ObjectPointer(0, 7), sprite.Texture);
        Assert.True(sprite.IsPacked);
        Assert.True(sprite.IsTightMesh);
        Assert.Equal(0, sprite.PackingRotation);
        Assert.Single(sprite.Outline);
        Assert.Equal([(0f, 0f), (1f, 0f), (0f, 1f)], sprite.Outline[0]);
    }

    [Fact]
    public void UnitySixHasAFourByteTrailer()
    {
        var bytes = new SpriteBytes().Name("a").Body().Zeros(4).ToArray();

        var result = SpriteReader.Read(bytes, "6000.0.78f1", false);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal("a", result.Value!.Name);
    }

    [Fact]
    public void RefusesAnObjectWithBytesLeftOver()
    {
        var bytes = new SpriteBytes().Name("a").Body().Zeros(4).ToArray();

        var result = SpriteReader.Read(bytes, "2021.3.45f2", false);

        Assert.False(result.IsOk);
        Assert.Contains("unread", result.Error);
    }

    [Fact]
    public void RefusesAnObjectThatRunsOut()
    {
        var bytes = new SpriteBytes().Name("a").Body().ToArray()[..40];

        var result = SpriteReader.Read(bytes, "2021.3.45f2", false);

        Assert.False(result.IsOk);
    }

    [Fact]
    public void RefusesAnUnknownOrOldVersion()
    {
        var bytes = new SpriteBytes().Name("a").Body().ToArray();

        Assert.False(SpriteReader.Read(bytes, "unknown", false).IsOk);
        Assert.False(SpriteReader.Read(bytes, "2017.4.0f1", false).IsOk);
    }

    [Fact]
    public void RefusesANegativeArrayCount()
    {
        var bytes = new SpriteBytes().Name("a").Floats(0, 0, 1, 1).Floats(0, 0).Floats(0, 0, 0, 0).Float(1).Floats(0, 0).U32(0).Byte(0).Align().Zeros(24).U32(uint.MaxValue).ToArray();

        var result = SpriteReader.Read(bytes, "2021.3.45f2", false);

        Assert.False(result.IsOk);
    }

    private sealed class SpriteBytes
    {
        private readonly List<byte> _bytes = [];

        public SpriteBytes Name(string text)
        {
            var encoded = Encoding.UTF8.GetBytes(text);
            return U32((uint)encoded.Length).Raw(encoded).Align();
        }

        public SpriteBytes Body()
        {
            return Floats(2, 0, 2, 2)
                .Floats(0, 0)
                .Floats(0, 0, 0, 0)
                .Float(100)
                .Floats(0.5f, 0.5f)
                .U32(0)
                .Byte(0).Align()
                .Zeros(24)
                .U32(0)
                .Zeros(12)
                .Pointer(0, 7)
                .Zeros(12)
                .U32(0)
                .U32(1)
                .Zeros(48)
                .Block(12)
                .U32(4)
                .U32(0)
                .U32(0)
                .U32(0)
                .Floats(2, 0, 2, 2)
                .Floats(0, 0)
                .Floats(0, 0)
                .U32(0x41)
                .Floats(0, 0, 0, 0)
                .Float(1)
                .U32(1)
                .U32(3)
                .Floats(0, 0)
                .Floats(1, 0)
                .Floats(0, 1)
                .U32(0);
        }

        public SpriteBytes U32(uint value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
            _bytes.AddRange(buffer.ToArray());
            return this;
        }

        public SpriteBytes Float(float value) => U32(BitConverter.SingleToUInt32Bits(value));

        public SpriteBytes Floats(params float[] values)
        {
            foreach (var value in values) Float(value);
            return this;
        }

        public SpriteBytes Pointer(int fileId, long pathId)
        {
            U32((uint)fileId);
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(buffer, pathId);
            _bytes.AddRange(buffer.ToArray());
            return this;
        }

        public SpriteBytes Block(int count) => U32((uint)count).Zeros(count).Align();

        public SpriteBytes Byte(byte value)
        {
            _bytes.Add(value);
            return this;
        }

        public SpriteBytes Zeros(int count)
        {
            _bytes.AddRange(new byte[count]);
            return this;
        }

        public SpriteBytes Raw(byte[] bytes)
        {
            _bytes.AddRange(bytes);
            return this;
        }

        public SpriteBytes Align()
        {
            while (_bytes.Count % 4 != 0) _bytes.Add(0);
            return this;
        }

        public byte[] ToArray() => _bytes.ToArray();
    }
}
