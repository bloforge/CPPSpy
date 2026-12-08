using System.IO;
using System.Numerics;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class MaterialReaderTests
{
    private sealed class Writer
    {
        private readonly MemoryStream _stream = new();

        public Writer Int(int value)
        {
            _stream.Write(BitConverter.GetBytes(value));
            return this;
        }

        public Writer Long(long value)
        {
            _stream.Write(BitConverter.GetBytes(value));
            return this;
        }

        public Writer Float(float value) => Int(BitConverter.SingleToInt32Bits(value));

        public Writer Bytes(params byte[] values)
        {
            _stream.Write(values);
            return this;
        }

        public Writer Str(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            Int(bytes.Length);
            _stream.Write(bytes);
            while (_stream.Length % 4 != 0) _stream.WriteByte(0);
            return this;
        }

        public Writer Pointer(int fileId, long pathId) => Int(fileId).Long(pathId);

        public byte[] ToArray() => _stream.ToArray();
    }

    private static MaterialReader.Info Parse(byte[] bytes, (int Major, int Minor) version)
    {
        var read = MaterialReader.ParseFields(bytes, version, false);
        Assert.True(read.IsOk, read.Error);
        return read.Value!;
    }

    [Fact]
    public void ReadsValidAndInvalidKeywordsAndTheRenderQueueFrom2021_3()
    {
        var bytes = new Writer()
            .Str("Lit")
            .Pointer(2, 99)
            .Int(2).Str("_EMISSION").Str("_ALPHA")
            .Int(1).Str("_OLD")
            .Int(4)
            .Bytes(1, 0, 0, 0)
            .Int(2000)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(0)
            .ToArray();
        var material = Parse(bytes, (2021, 3));
        Assert.Equal("Lit", material.Name);
        Assert.Equal(new ObjectPointer(2, 99), material.Shader);
        Assert.Equal(["_EMISSION", "_ALPHA"], material.Keywords);
        Assert.Equal(2000, material.RenderQueue);
        Assert.Empty(material.Textures);
    }

    [Fact]
    public void ReadsTexturesFloatsAndColorsOn2019()
    {
        var bytes = new Writer()
            .Str("Ground")
            .Pointer(0, 0)
            .Str("")
            .Int(0)
            .Bytes(0, 0, 0, 0)
            .Int(3000)
            .Int(0)
            .Int(0)
            .Int(1).Str("_MainTex").Pointer(0, 77).Float(2f).Float(3f).Float(0.5f).Float(0.25f)
            .Int(1).Str("_Smoothness").Float(0.75f)
            .Int(1).Str("_Color").Float(1f).Float(0.5f).Float(0f).Float(1f)
            .ToArray();
        var material = Parse(bytes, (2019, 4));
        Assert.Equal(3000, material.RenderQueue);
        var texture = Assert.Single(material.Textures);
        Assert.Equal("_MainTex", texture.Name);
        Assert.Equal(new ObjectPointer(0, 77), texture.Texture);
        Assert.Equal(new Vector2(2f, 3f), texture.Scale);
        Assert.Equal(new Vector2(0.5f, 0.25f), texture.Offset);
        Assert.Empty(material.Ints);
        Assert.Equal(("_Smoothness", 0.75f), Assert.Single(material.Floats));
        Assert.Equal(("_Color", new Vector4(1f, 0.5f, 0f, 1f)), Assert.Single(material.Colors));
    }

    [Fact]
    public void ReadsIntegerPropertiesFrom2021_1()
    {
        var bytes = new Writer()
            .Str("Mask")
            .Pointer(0, 1)
            .Str("")
            .Int(0)
            .Bytes(0, 0, 0, 0)
            .Int(2000)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(1).Str("_Cull").Int(2)
            .Int(0)
            .Int(0)
            .ToArray();
        var material = Parse(bytes, (2021, 1));
        Assert.Equal(("_Cull", 2), Assert.Single(material.Ints));
        Assert.Empty(material.Floats);
        Assert.Empty(material.Colors);
    }

    [Fact]
    public void SplitsTheSingleKeywordStringOnUnity5()
    {
        var bytes = new Writer()
            .Str("Old")
            .Pointer(0, 5)
            .Str("_NORMALMAP  _SPECULAR")
            .Int(0)
            .Bytes(0, 0, 0, 0)
            .Int(2000)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(0)
            .ToArray();
        var material = Parse(bytes, (5, 6));
        Assert.Equal(["_NORMALMAP", "_SPECULAR"], material.Keywords);
    }

    [Fact]
    public void RejectsAPropertyCountThatRunsPastTheObject()
    {
        var bytes = new Writer()
            .Str("Bad")
            .Pointer(0, 1)
            .Str("")
            .Int(0)
            .Bytes(0, 0, 0, 0)
            .Int(0)
            .Int(0)
            .Int(0)
            .Int(int.MaxValue)
            .ToArray();
        Assert.False(MaterialReader.ParseFields(bytes, (2019, 4), false).IsOk);
    }

    [Fact]
    public void RejectsAnObjectThatEndsInsideTheShaderPointer()
    {
        var bytes = new Writer().Str("Cut").Int(0).ToArray();
        Assert.False(MaterialReader.ParseFields(bytes, (2021, 3), false).IsOk);
    }
}
