using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class AddressMatchTests
{
    [Theory]
    [InlineData(0x1234ABCDUL, "34ab")]
    [InlineData(0x1234ABCDUL, "0x1234abcd")]
    [InlineData(0x0001F00CUL, "0x1F00C")]
    [InlineData(0x0001F00CUL, "0001f00c")]
    public void MatchesHexWithOrWithoutPrefix(ulong address, string query) => Assert.True(ExplorerBuilder.AddressMatches(address, query));

    [Theory]
    [InlineData(0x1234ABCDUL, "0x")]
    [InlineData(0x1234ABCDUL, "0x9999")]
    public void RejectsOtherAddresses(ulong address, string query) => Assert.False(ExplorerBuilder.AddressMatches(address, query));
}
