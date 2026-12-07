using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public sealed class HookPackTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-hookpack-" + Guid.NewGuid().ToString("N"));

    public HookPackTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string json)
    {
        string path = Path.Combine(_folder, "game.hooks.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void MissingKeyAndInputReadAsEmptyText()
    {
        var result = Workspace.LoadHookPack(Write("[{\"Kind\":\"Method\",\"Name\":\"get_IsPremium\",\"Input\":\"true\"}]"));
        Assert.True(result.IsOk, result.Error);
        var entry = Assert.Single(result.Value!);
        Assert.Equal("", entry.Key);
        Assert.Equal("true", entry.Input);
    }

    [Fact]
    public void NullElementIsRefusedAndNamesTheFile()
    {
        var result = Workspace.LoadHookPack(Write("[{\"Kind\":\"Method\",\"Key\":\"A::B()\",\"Name\":\"B\",\"Input\":\"true\"},null]"));
        Assert.False(result.IsOk);
        Assert.Contains("game.hooks.json", result.Error);
    }

    [Fact]
    public void ValidEntryKeepsEveryField()
    {
        var result = Workspace.LoadHookPack(Write("[{\"Kind\":\"Field\",\"Key\":\"Player::health\",\"Name\":\"health\",\"Input\":\"0x10\"}]"));
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new HookPackEntry(HookKind.Field, "Player::health", "health", "0x10"), Assert.Single(result.Value!));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{\"Kind\":\"Bogus\",\"Key\":\"A\",\"Name\":\"A\",\"Input\":\"1\"}]")]
    [InlineData("not json")]
    public void EmptyOrUnreadableFileIsRefused(string json) => Assert.False(Workspace.LoadHookPack(Write(json)).IsOk);
}
