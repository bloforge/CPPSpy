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

    [Fact]
    public void A_rename_to_the_original_name_with_spaces_is_removed()
    {
        using var project = Create();
        project.SetRename("sub_1000", "Update");
        project.SetRename("sub_1000", "  sub_1000  ");

        Assert.Empty(project.Renames());
    }

    [Fact]
    public void HasBookmark_finds_only_the_bookmarked_address()
    {
        using var project = Create();
        project.SetBookmark(0x1000, "start");

        Assert.True(project.HasBookmark(0x1000));
        Assert.False(project.HasBookmark(0x1004));
    }

    [Fact]
    public void Changed_is_raised_only_when_something_changes()
    {
        using var project = Create();
        project.SetMeta("notes", "{}");
        int changes = 0;
        project.Changed += () => changes++;

        project.SetMeta("notes", "{}");
        project.SetRename("sub_1000", null);
        project.SetComment(0x1000, null);
        project.RemoveBookmark(0x1000);
        Assert.Equal(0, changes);

        project.SetMeta("notes", "{\"a\":\"b\"}");
        project.SetRename("sub_1000", "Update");
        project.SetRename("sub_1000", "Update");
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Notes_skip_stored_entries_without_text()
    {
        var image = ElfLoader.Load(ElfTransactionTests.MakeLibrary(), "libil2cpp.so").Unwrap();
        using var workspace = Workspace.Attach(image, Project.Create(image).Unwrap());
        workspace.Project.SetMeta("notes", "{\"Game.Player\":null,\"Game.Enemy\":\"  \",\"Game.Boss\":\"final\"}");

        var notes = workspace.Notes();

        Assert.Equal(["Game.Boss"], notes.Keys);
        Assert.Equal("final", notes["Game.Boss"]);
    }

    [Fact]
    public void Opening_another_database_fails_and_leaves_it_unchanged()
    {
        string path = Path.Combine(_folder, "other.db");
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE items (id INTEGER)";
            command.ExecuteNonQuery();
        }
        byte[] before = File.ReadAllBytes(path);

        var opened = Project.Open(path);

        Assert.False(opened.IsOk);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void A_saved_project_opens_again()
    {
        string path = Path.Combine(_folder, "game.cppspy");
        using (var project = Create())
        {
            project.SetRename("sub_1000", "Update");
            Assert.True(project.SaveAs(path).IsOk);
        }

        using var opened = Project.Open(path).Unwrap();

        Assert.Equal("Update", opened.Renames()["sub_1000"]);
    }

    [Fact]
    public void Field_name_edits_skip_stored_entries_without_a_name()
    {
        var image = ElfLoader.Load(ElfTransactionTests.MakeLibrary(), "libil2cpp.so").Unwrap();
        using var workspace = Workspace.Attach(image, Project.Create(image).Unwrap());
        workspace.Project.SetMeta("field_names", "{\"Game.Player.a\":null,\"Game.Player.b\":\"\",\"Game.Player.c\":\"health\"}");

        var edits = workspace.FieldNameEdits();

        Assert.Equal(["Game.Player.c"], edits.Keys);
    }

    private static Project Create() => Project.Create(ElfLoader.Load(ElfTransactionTests.MakeLibrary(), "libil2cpp.so").Unwrap()).Unwrap();
}
