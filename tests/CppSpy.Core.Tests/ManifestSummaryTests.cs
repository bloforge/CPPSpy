using CppSpy.Core.Manifest;
using static CppSpy.Core.Tests.AxmlTestBuilder;

namespace CppSpy.Core.Tests;

public class ManifestSummaryTests
{
    [Fact]
    public void DescribesPackageVersionsSdkPermissionsAndComponents()
    {
        var bytes = Build(
            Pool(false, "android", AndroidUri, "manifest", "package", "com.example.game", "versionCode", "versionName", "1.2.3",
                "uses-sdk", "minSdkVersion", "targetSdkVersion", "uses-permission", "name", "android.permission.INTERNET",
                "application", "activity", ".MainActivity", "exported", "service", "com.other.Sync"),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2, new Attr(NoIndex, 3, 4, 0, 0), new Attr(1, 5, NoIndex, 0x10, 42), new Attr(1, 6, 7, 0, 0)),
            ElementStart(NoIndex, 8, new Attr(1, 9, NoIndex, 0x10, 21)),
            ElementEnd(NoIndex, 8),
            ElementStart(NoIndex, 11, new Attr(1, 12, 13, 0, 0)),
            ElementEnd(NoIndex, 11),
            ElementStart(NoIndex, 14),
            ElementStart(NoIndex, 15, new Attr(1, 12, 16, 0, 0), new Attr(1, 17, NoIndex, 0x12, 1)),
            ElementEnd(NoIndex, 15),
            ElementStart(NoIndex, 18, new Attr(1, 12, 19, 0, 0)),
            ElementEnd(NoIndex, 18),
            ElementEnd(NoIndex, 14),
            ElementEnd(NoIndex, 2));

        var result = ManifestSummary.Describe(bytes);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(
            "package: com.example.game\n" +
            "version code: 42\n" +
            "version name: 1.2.3\n" +
            "min sdk: 21\n" +
            "target sdk: not set\n" +
            "debuggable: not set\n" +
            "application class: not set\n" +
            "launch activity: not set\n" +
            "permissions: 1\n" +
            "  android.permission.INTERNET\n" +
            "components: 2\n" +
            "  activity com.example.game.MainActivity exported: true\n" +
            "  service com.other.Sync exported: not set\n",
            result.Value);
    }

    [Fact]
    public void ManifestWithoutOptionalElementsSaysNotSet()
    {
        var result = ManifestSummary.Describe(Build(Pool(false, "manifest"), ElementStart(NoIndex, 0), ElementEnd(NoIndex, 0)));

        Assert.Equal(
            "package: not set\n" +
            "version code: not set\n" +
            "version name: not set\n" +
            "min sdk: not set\n" +
            "target sdk: not set\n" +
            "debuggable: not set\n" +
            "application class: not set\n" +
            "launch activity: not set\n" +
            "permissions: 0\n" +
            "components: 0\n",
            result.Value);
    }

    [Fact]
    public void NamesTheActivityWithTheLauncherFilter()
    {
        var bytes = Build(
            Pool(false, "android", AndroidUri, "manifest", "package", "com.example.game", "application", "activity", "name", ".Other",
                ".Main", "intent-filter", "action", "android.intent.action.MAIN", "category", "android.intent.category.LAUNCHER"),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2, new Attr(NoIndex, 3, 4, 0, 0)),
            ElementStart(NoIndex, 5),
            ElementStart(NoIndex, 6, new Attr(1, 7, 8, 0, 0)),
            ElementEnd(NoIndex, 6),
            ElementStart(NoIndex, 6, new Attr(1, 7, 9, 0, 0)),
            ElementStart(NoIndex, 10),
            ElementStart(NoIndex, 11, new Attr(1, 7, 12, 0, 0)),
            ElementEnd(NoIndex, 11),
            ElementStart(NoIndex, 13, new Attr(1, 7, 14, 0, 0)),
            ElementEnd(NoIndex, 13),
            ElementEnd(NoIndex, 10),
            ElementEnd(NoIndex, 6),
            ElementEnd(NoIndex, 5),
            ElementEnd(NoIndex, 2));

        Assert.Contains("launch activity: com.example.game.Main\n", ManifestSummary.Describe(bytes).Unwrap());
    }

    [Fact]
    public void CountsPermissionsAskedForFromSdk23()
    {
        var bytes = Build(
            Pool(false, "android", AndroidUri, "manifest", "uses-permission-sdk-23", "name", "android.permission.CAMERA"),
            NamespaceStart(0, 1),
            ElementStart(NoIndex, 2),
            ElementStart(NoIndex, 3, new Attr(1, 4, 5, 0, 0)),
            ElementEnd(NoIndex, 3),
            ElementEnd(NoIndex, 2));

        Assert.Contains("permissions: 1\n  android.permission.CAMERA\n", ManifestSummary.Describe(bytes).Unwrap());
    }

    [Fact]
    public void ReportsDecodeFailures()
    {
        var result = ManifestSummary.Describe(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });

        Assert.Equal("manifest is not binary xml", result.Error);
    }
}
