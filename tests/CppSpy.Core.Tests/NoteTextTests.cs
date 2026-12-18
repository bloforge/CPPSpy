using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class NoteTextTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void EmptyNoteIsRemoved(string? text) => Assert.Null(NoteText.Clean(text));

    [Fact]
    public void SurroundingWhitespaceIsTrimmed() => Assert.Equal("boss health", NoteText.Clean("  boss health \n"));

    [Fact]
    public void InnerLineBreaksAreKept() => Assert.Equal("first line\nsecond line", NoteText.Clean("first line\r\nsecond line"));
}
