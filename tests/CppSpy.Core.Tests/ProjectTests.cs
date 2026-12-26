namespace CppSpy.Core.Tests;

public sealed class ProjectTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cppspy-project").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Opening_a_file_that_is_not_a_database_fails_and_releases_the_file()
    {
        string path = Path.Combine(_folder, "broken.cppspy");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)0x41, 4096).ToArray());

        var opened = Project.Open(path);

        Assert.False(opened.IsOk);
        File.Delete(path);
        Assert.False(File.Exists(path));
    }
}
