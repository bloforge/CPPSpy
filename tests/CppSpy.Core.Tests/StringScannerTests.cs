using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class StringScannerTests
{
    private const ulong Base = 0x100000;

    private static BinaryImage Image(byte[] raw) =>
        new()
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RW") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
        };

    private static byte[] Utf16(string text)
    {
        var bytes = new byte[text.Length * 2];
        for (int i = 0; i < text.Length; i++) bytes[i * 2] = (byte)text[i];
        return bytes;
    }

    [Fact]
    public void FindsAlignedUtf16Run()
    {
        var raw = new byte[16];
        Utf16("Hello").CopyTo(raw, 0);

        var found = StringScanner.Scan(Image(raw));

        var hello = Assert.Single(found, s => s.Encoding == StringEncoding.Utf16Le);
        Assert.Equal(Base, hello.Addr);
        Assert.Equal(0UL, hello.Offset);
        Assert.Equal("Hello", hello.Text);
    }

    [Fact]
    public void IgnoresUtf16RunShorterThanMinimumLength()
    {
        var raw = new byte[16];
        Utf16("abc").CopyTo(raw, 0);

        var found = StringScanner.Scan(Image(raw));

        Assert.DoesNotContain(found, s => s.Encoding == StringEncoding.Utf16Le);
    }

    [Fact]
    public void FindsUtf16RunAfterShortRunAndNonText()
    {
        var raw = new byte[32];
        Utf16("ab").CopyTo(raw, 0);
        Utf16("test").CopyTo(raw, 12);

        var found = StringScanner.Scan(Image(raw));

        var test = Assert.Single(found, s => s.Encoding == StringEncoding.Utf16Le);
        Assert.Equal(Base + 12, test.Addr);
        Assert.Equal("test", test.Text);
    }

    [Fact]
    public void FindsAsciiRunAsUtf8()
    {
        var raw = new byte[16];
        System.Text.Encoding.ASCII.GetBytes("name").CopyTo(raw, 4);

        var found = StringScanner.Scan(Image(raw));

        var name = Assert.Single(found, s => s.Encoding == StringEncoding.Utf8);
        Assert.Equal(Base + 4, name.Addr);
        Assert.Equal("name", name.Text);
    }
}
