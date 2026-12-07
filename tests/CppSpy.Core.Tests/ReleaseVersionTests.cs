namespace CppSpy.Core.Tests;

public class ReleaseVersionTests
{
    [Theory]
    [InlineData("v0.8.5", "0.8.6")]
    [InlineData("V0.8.5", "0.8.6")]
    [InlineData("0.8.5", "0.8.6")]
    [InlineData("v0.9.0", "0.10.0")]
    public void OlderReleaseIsReported(string publishedTag, string runningVersion) =>
        Assert.True(ReleaseVersion.IsOlder(publishedTag, runningVersion));

    [Theory]
    [InlineData("v0.10.0", "0.9.0")]
    [InlineData("v1.0.0", "0.99.99")]
    public void VersionNumbersAreComparedNumerically(string publishedTag, string runningVersion) =>
        Assert.False(ReleaseVersion.IsOlder(publishedTag, runningVersion));

    [Theory]
    [InlineData("v0.8.6", "0.8.6")]
    [InlineData("v0.8.7", "0.8.6")]
    public void SameOrNewerReleaseIsNotReported(string publishedTag, string runningVersion) =>
        Assert.False(ReleaseVersion.IsOlder(publishedTag, runningVersion));

    [Theory]
    [InlineData("nightly", "0.8.6")]
    [InlineData("v0.8.5-rc1", "0.8.6")]
    [InlineData("v0.8.5", "dev")]
    public void UnparseableVersionIsNotReported(string publishedTag, string runningVersion) =>
        Assert.False(ReleaseVersion.IsOlder(publishedTag, runningVersion));
}
