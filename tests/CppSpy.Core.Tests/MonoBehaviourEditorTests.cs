using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class MonoBehaviourEditorTests
{
    private const string PlayerPayload =
        "01000000" + "00000064" + "01000000" + "00000002" + "6162" + "0000" + "00000000" + "0000000000000007";

    private const string PlayerJson =
        "{\"type\":\"Player\",\"fields\":{\"level\":1,\"hp\":100,\"alive\":true,\"name\":\"ab\",\"target\":{\"fileId\":0,\"pathId\":7}}}";

    private static AssetValue Player() => new("Player", AssetKind.Struct, "Player", null,
    [
        new AssetValue("level", AssetKind.I8, "sbyte", (sbyte)1, null),
        new AssetValue("hp", AssetKind.I32, "int", 100, null),
        new AssetValue("alive", AssetKind.Bool, "bool", true, null),
        new AssetValue("name", AssetKind.String, "string", "ab", null),
        new AssetValue("target", AssetKind.PPtr, "PPtr", new Dictionary<string, object?> { ["fileId"] = 0, ["pathId"] = 7L }, null),
    ]);

    private static AssetRow Behaviour(string payloadHex)
    {
        byte[] payload = Convert.FromHexString(payloadHex);
        byte[] behaviour = new Writer().I32(0).I64(5).Byte(1).Pad4().I32(0).I64(2).Prefixed("Foo").Raw(payload).ToArray();
        byte[] file = BuildSerialized(17, [(114, true)], [(1, 0, behaviour)]);
        var serialized = SerializedFile.Open(file).Value!;
        return new AssetRow("file.assets", serialized, serialized.Objects[0], "MonoBehaviour", "Foo");
    }

    private static byte[] Expected(AssetRow row, string payloadHex)
    {
        byte[] original = row.Serialized.ObjectBytes(row.Object).Value!;
        int header = original.Length - Convert.FromHexString(PlayerPayload).Length;
        return original[..header].Concat(Convert.FromHexString(payloadHex)).ToArray();
    }

    [Fact]
    public void UnchangedValuesGiveTheOriginalObject()
    {
        var row = Behaviour(PlayerPayload);

        var result = MonoBehaviourEditor.Apply(row, Player(), PlayerJson);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(row.Serialized.ObjectBytes(row.Object).Value, result.Value);
    }

    [Fact]
    public void ChangedNumberOnlyChangesItsBytes()
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace("\"hp\":100", "\"hp\":101");

        var result = MonoBehaviourEditor.Apply(row, Player(), json);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(Expected(row, PlayerPayload.Replace("00000064", "00000065")), result.Value);
    }

    [Fact]
    public void ChangedStringChangesLengthAndPadding()
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace("\"name\":\"ab\"", "\"name\":\"xyz\"");
        string payload = "01000000" + "00000064" + "01000000" + "00000003" + "78797A" + "00" + "00000000" + "0000000000000007";

        var result = MonoBehaviourEditor.Apply(row, Player(), json);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(Expected(row, payload), result.Value);
    }

    [Theory]
    [InlineData("\"alive\":true,")]
    [InlineData(",\"name\":\"ab\"")]
    public void MissingFieldIsRefused(string removed)
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace(removed, "");

        var result = MonoBehaviourEditor.Apply(row, Player(), json);

        Assert.False(result.IsOk);
        Assert.Contains("missing field", result.Error);
    }

    [Fact]
    public void ExtraFieldIsRefused()
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace("\"hp\":100", "\"hp\":100,\"extra\":1");

        var result = MonoBehaviourEditor.Apply(row, Player(), json);

        Assert.False(result.IsOk);
        Assert.Contains("unknown field extra", result.Error);
    }

    [Theory]
    [InlineData("\"hp\":100", "\"hp\":\"x\"")]
    [InlineData("\"alive\":true", "\"alive\":1")]
    [InlineData("\"name\":\"ab\"", "\"name\":5")]
    [InlineData("\"hp\":100", "\"hp\":1.5")]
    public void WrongTypeIsRefused(string original, string replacement)
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace(original, replacement);

        var result = MonoBehaviourEditor.Apply(row, Player(), json);

        Assert.False(result.IsOk);
    }

    [Theory]
    [InlineData("\"level\":1", "\"level\":200")]
    [InlineData("\"level\":1", "\"level\":-129")]
    [InlineData("\"hp\":100", "\"hp\":4294967296")]
    public void OutOfRangeNumberIsRefused(string original, string replacement)
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace(original, replacement);

        var result = MonoBehaviourEditor.Apply(row, Player(), json);

        Assert.False(result.IsOk);
        Assert.Contains("range", result.Error);
    }

    [Fact]
    public void PPtrNeedsExactlyFileIdAndPathId()
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace("{\"fileId\":0,\"pathId\":7}", "{\"fileId\":0}");

        Assert.False(MonoBehaviourEditor.Apply(row, Player(), json).IsOk);
    }

    [Fact]
    public void JsonForAnotherTypeIsRefused()
    {
        var row = Behaviour(PlayerPayload);
        string json = PlayerJson.Replace("\"type\":\"Player\"", "\"type\":\"Enemy\"");

        Assert.False(MonoBehaviourEditor.Apply(row, Player(), json).IsOk);
    }

    [Fact]
    public void ObjectWhoseValuesDoNotEncodeBackIsRefused()
    {
        var row = Behaviour(PlayerPayload + "0000");

        var result = MonoBehaviourEditor.Apply(row, Player(), PlayerJson);

        Assert.False(result.IsOk);
        Assert.Contains("original bytes", result.Error);
    }

    [Fact]
    public void ArrayKeepsItsLengthAndItsElementRange()
    {
        var row = Behaviour("00000003" + "010203" + "00");
        var root = new AssetValue("Data", AssetKind.Struct, "Data", null,
        [
            new AssetValue("bytes", AssetKind.Array, "byte[]", null,
            [
                new AssetValue("[0]", AssetKind.U8, "byte", (byte)1, null),
                new AssetValue("[1]", AssetKind.U8, "byte", (byte)2, null),
                new AssetValue("[2]", AssetKind.U8, "byte", (byte)3, null),
            ]),
        ]);
        const string same = "{\"type\":\"Data\",\"fields\":{\"bytes\":[1,2,3]}}";

        Assert.True(MonoBehaviourEditor.Apply(row, root, same).IsOk);
        Assert.False(MonoBehaviourEditor.Apply(row, root, "{\"type\":\"Data\",\"fields\":{\"bytes\":[1,2]}}").IsOk);
        Assert.False(MonoBehaviourEditor.Apply(row, root, "{\"type\":\"Data\",\"fields\":{\"bytes\":[1,2,300]}}").IsOk);
    }

    [Fact]
    public void LittleEndianValuesAreWrittenLowByteFirst()
    {
        byte[] expected = Convert.FromHexString(
            "01000000" + "64000000" + "01000000" + "02000000" + "6162" + "0000" + "00000000" + "0700000000000000");

        Assert.Equal(expected, MonoBehaviourEditor.Encode(Player(), big: false).Value);
    }
}
