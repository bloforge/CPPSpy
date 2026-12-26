namespace CppSpy.Core.Tests;

public class ElfTypeNameTests
{
    [Theory]
    [InlineData(0x6474e553u, "GNU_PROPERTY")]
    [InlineData(1u, "LOAD")]
    [InlineData(0x12345u, "0x12345")]
    public void SegmentTypesHaveNames(uint type, string name) => Assert.Equal(name, ElfLoader.SegmentTypeName(type));
}
