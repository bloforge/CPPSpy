using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class TextAssetEncoderTests
{
    [Fact]
    public void BigEndianNameAndTextArePaddedToFourBytes()
    {
        byte[] expected = Convert.FromHexString("00000002" + "6869" + "0000" + "00000003" + "78797A" + "00");

        Assert.Equal(expected, TextAssetEncoder.Encode("hi", Bytes("xyz"), bigEndian: true));
    }

    [Fact]
    public void LittleEndianLengthsAreWrittenLowByteFirst()
    {
        byte[] expected = Convert.FromHexString("02000000" + "6869" + "0000" + "03000000" + "78797A" + "00");

        Assert.Equal(expected, TextAssetEncoder.Encode("hi", Bytes("xyz"), bigEndian: false));
    }

    [Fact]
    public void NameOfFourBytesGetsNoPadding()
    {
        byte[] expected = Convert.FromHexString("00000004" + "61626364" + "00000000");

        Assert.Equal(expected, TextAssetEncoder.Encode("abcd", [], bigEndian: true));
    }

    [Fact]
    public void EmptyNameAndTextAreTwoZeroLengths()
    {
        byte[] expected = Convert.FromHexString("0000000000000000");

        Assert.Equal(expected, TextAssetEncoder.Encode("", [], bigEndian: true));
    }

    [Fact]
    public void NonTextAssetIsRefused()
    {
        var row = Row("hi") with { TypeName = "MonoBehaviour" };

        Assert.False(AssetEditSession.EncodeText(row, Bytes("x")).IsOk);
    }

    private static AssetRow Row(string name)
    {
        byte[] file = BuildSerialized(17, [(49, false)], [(1, 0, new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray())]);
        var serialized = SerializedFile.Open(file).Value!;
        return new AssetRow("file.assets", serialized, serialized.Objects[0], "TextAsset", name);
    }
}
