namespace CppSpy.Core.Tests;

public class ElfTypeNameTests
{
    [Theory]
    [InlineData(0x6474e553u, "GNU_PROPERTY")]
    [InlineData(1u, "LOAD")]
    [InlineData(0x12345u, "0x12345")]
    public void SegmentTypesHaveNames(uint type, string name) => Assert.Equal(name, ElfLoader.SegmentTypeName(type));

    [Theory]
    [InlineData(16u, "PREINIT_ARRAY")]
    [InlineData(19u, "RELR")]
    [InlineData(0x60000001u, "ANDROID_REL")]
    [InlineData(0x60000002u, "ANDROID_RELA")]
    [InlineData(0x6fffff00u, "ANDROID_RELR")]
    [InlineData(0x6ffffffdu, "VERDEF")]
    [InlineData(0x70000000u, "0x70000000")]
    public void SectionTypesHaveNames(uint type, string name) => Assert.Equal(name, ElfLoader.SectionTypeName(type));

    [Theory]
    [InlineData(0x6ul, "AX")]
    [InlineData(0x403ul, "AWT")]
    [InlineData(0x0ul, "")]
    public void SectionFlagsUseReadelfLetters(ulong flags, string text) => Assert.Equal(text, ElfLoader.SectionFlags(flags));
}
