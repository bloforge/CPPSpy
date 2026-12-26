using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class ByteCursorTests
{
    [Fact]
    public void ReadSingleReadsALittleEndianFloat()
    {
        var cursor = new ByteCursor(BitConverter.GetBytes(1.5f), 0, 4, false);

        Assert.Equal(1.5f, cursor.ReadSingle());
        Assert.Equal(4, cursor.Position);
    }

    [Fact]
    public void ReadSingleFollowsBigEndian()
    {
        var cursor = new ByteCursor([0x3F, 0xC0, 0x00, 0x00], 0, 4, true);

        Assert.Equal(1.5f, cursor.ReadSingle());
    }
}
