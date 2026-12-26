using CppSpy.Core.Packages;
using static CppSpy.Core.Tests.AxmlTestBuilder;

namespace CppSpy.Core.Tests;

public class PackageTextTests
{
    [Fact]
    public void Text_is_read_without_its_byte_order_mark() =>
        Assert.Equal("let a = \"é\";\r\n", PackageText.Decode([0xEF, 0xBB, 0xBF, .. "let a = \"é\";\r\n"u8]).Unwrap());

    [Fact]
    public void Bytes_that_are_not_text_are_refused()
    {
        Assert.False(PackageText.Decode([1, 0, 2]).IsOk);
        Assert.False(PackageText.Decode([0xFF, 0xFE, 0x41]).IsOk);
    }

    [Fact]
    public void Utf16_text_with_a_byte_order_mark_is_read()
    {
        Assert.Equal("ab\n", PackageText.Decode([0xFF, 0xFE, (byte)'a', 0, (byte)'b', 0, (byte)'\n', 0]).Unwrap());
        Assert.Equal("ab", PackageText.Decode([0xFE, 0xFF, 0, (byte)'a', 0, (byte)'b']).Unwrap());
        Assert.False(PackageText.Decode([0xFF, 0xFE, 0x00, 0xD8]).IsOk);
    }

    [Fact]
    public void Compiled_xml_is_shown_as_xml()
    {
        var layout = Build(Pool(false, "LinearLayout"), ElementStart(NoIndex, 0), ElementEnd(NoIndex, 0));

        Assert.Contains("<LinearLayout />", PackageText.Decode(layout).Unwrap());
    }

    [Fact]
    public void A_file_over_the_limit_is_refused() => Assert.False(PackageText.Decode(new byte[PackageText.MaxBytes + 1]).IsOk);

    [Fact]
    public void A_very_long_line_is_broken_up()
    {
        string text = PackageText.BreakLongLines(new string('a', 9000) + "\nb");
        Assert.Equal([4000, 4000, 1000, 1], text.Split('\n').Select(line => line.Length));
    }

    [Fact]
    public void A_line_is_not_broken_inside_a_surrogate_pair()
    {
        string text = PackageText.BreakLongLines(new string('a', 3999) + "😀b");
        Assert.Equal(new string('a', 3999) + "😀\nb", text);
    }
}
