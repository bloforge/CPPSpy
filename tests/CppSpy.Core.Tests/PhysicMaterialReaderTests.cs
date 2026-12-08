using System.IO;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class PhysicMaterialReaderTests
{
    private static byte[] Bytes(params byte[][] parts)
    {
        using var stream = new MemoryStream();
        foreach (var part in parts) stream.Write(part);
        return stream.ToArray();
    }

    private static byte[] Int(int value) => BitConverter.GetBytes(value);

    private static byte[] Float(float value) => BitConverter.GetBytes(value);

    private static byte[] Str(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var padded = new byte[(bytes.Length + 3) & ~3];
        bytes.CopyTo(padded, 0);
        return Bytes(Int(bytes.Length), padded);
    }

    [Fact]
    public void ReadsFrictionBouncinessAndCombineModes()
    {
        var data = Bytes(Str("Ice"), Float(0.1f), Float(0.05f), Float(0f), Int(1), Int(3));

        var read = PhysicMaterialReader.ParseFields(data, false);

        Assert.True(read.IsOk, read.Error);
        var material = read.Value!;
        Assert.Equal("Ice", material.Name);
        Assert.Equal(0.1f, material.DynamicFriction);
        Assert.Equal(0.05f, material.StaticFriction);
        Assert.Equal(0f, material.Bounciness);
        Assert.Equal(1, material.FrictionCombine);
        Assert.Equal(3, material.BounceCombine);
    }

    [Fact]
    public void RejectsBytesAfterTheFields()
    {
        var data = Bytes(Str("Ice"), Float(0.1f), Float(0.05f), Float(0f), Int(0), Int(0), Int(0));

        Assert.False(PhysicMaterialReader.ParseFields(data, false).IsOk);
    }

    [Fact]
    public void RejectsAnObjectThatEndsEarly()
    {
        var data = Bytes(Str("Ice"), Float(0.1f));

        Assert.False(PhysicMaterialReader.ParseFields(data, false).IsOk);
    }
}
