using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TextAssetContentTests
{
    [Theory]
    [InlineData("hello\r\nworld\t!", true)]
    [InlineData("", true)]
    [InlineData("caf\u00e9", true)]
    [InlineData("a\0b", false)]
    [InlineData("a\u0001b", false)]
    public void TextIsToldApartFromBinary(string text, bool expected) =>
        Assert.Equal(expected, TextAssetContent.IsText(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void InvalidUtf8IsBinary() =>
        Assert.False(TextAssetContent.IsText([0x41, 0xC3, 0x28]));

    [Fact]
    public void ByteOrderMarkIsAllowed() =>
        Assert.True(TextAssetContent.IsText([0xEF, 0xBB, 0xBF, 0x61]));

    [Theory]
    [InlineData("{\"a\": [1, 2]}", ".json")]
    [InlineData("  [1, 2, 3]", ".json")]
    [InlineData("[section]\nkey=1", ".txt")]
    [InlineData("<?xml version=\"1.0\"?><a/>", ".xml")]
    [InlineData("plain words", ".txt")]
    [InlineData("", ".txt")]
    public void ExtensionFollowsTheContent(string text, string extension) =>
        Assert.Equal(extension, TextAssetContent.Extension(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void BinaryContentKeepsTheBytesExtension() =>
        Assert.Equal(".bytes", TextAssetContent.Extension([0x00, 0x01, 0xFF]));

    [Fact]
    public void JsonAfterAByteOrderMarkIsJson() =>
        Assert.Equal(".json", TextAssetContent.Extension([0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}']));
}
