using Microsoft.Data.Sqlite;

namespace CppSpy.Core;

public sealed record Bookmark(ulong Addr, string Label, string Color);

public sealed class Project : IDisposable
{
    public const string DefaultBookmarkColor = "#FFD700";
    private SqliteConnection _db;

    private Project(SqliteConnection database, string? path)
    {
        _db = database;
        FilePath = path;
    }

    public string? FilePath { get; private set; }
    public string BinaryPath => GetMeta("binary_path") ?? "";
    public string BinarySha256 => GetMeta("binary_sha256") ?? "";

    public event Action? Changed;

    public static Result<Project> Create(BinaryImage image, string? path = null)
    {
        SqliteConnection? database = null;
        try
        {
            if (path is not null && File.Exists(path)) File.Delete(path);
            database = Connect(path);
            Exec(database, Schema);
            var project = new Project(database, path);
            project.SetMeta("binary_path", image.Path);
            project.SetMeta("binary_sha256", image.Sha256);
            project.SetMeta("arch", image.Arch);
            project.SetMeta("created_at", DateTime.UtcNow.ToString("o"));
            return Result<Project>.Ok(project);
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            database?.Dispose();
            return Result<Project>.Fail($"failed to create project {(path ?? ":memory:")}: {exception.Message}");
        }
    }

    public static Result<Project> Open(string path)
    {
        if (!File.Exists(path)) return Result<Project>.Fail($"project file not found: {path}");
        SqliteConnection? database = null;
        try
        {
            database = Connect(path);
            if (!HasMeta(database))
            {
                database.Dispose();
                return Result<Project>.Fail($"{path} is not a CPPSpy project (missing metadata)");
            }
            Exec(database, Schema);
            return Result<Project>.Ok(new Project(database, path));
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            database?.Dispose();
            return Result<Project>.Fail($"failed to open project {path}: {exception.Message}");
        }
    }

    public Result<bool> SaveAs(string path)
    {
        try
        {
            string full = Path.GetFullPath(path);
            if (FilePath is not null && string.Equals(Path.GetFullPath(FilePath), full, StringComparison.OrdinalIgnoreCase))
                return Result<bool>.Ok(true);
            if (File.Exists(full)) File.Delete(full);

            using (var destination = Connect(full))
                _db.BackupDatabase(destination);
            SqliteConnection.ClearAllPools();

            _db.Dispose();
            _db = Connect(full);
            FilePath = full;
            return Result<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to save project to {path}: {exception.Message}");
        }
    }

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
    }

    public bool Matches(BinaryImage image) =>
        string.Equals(BinarySha256, image.Sha256, StringComparison.OrdinalIgnoreCase);

    public void ApplyTo(BinaryImage image)
    {
        image.Comments.Clear();
        foreach (var (address, text) in Comments()) image.Comments[address] = text;

        var renames = Renames();
        foreach (var function in image.Functions)
            if (renames.TryGetValue(function.Name, out var userName)) function.UserName = userName;

        foreach (var patch in Patches())
            Analysis.Patcher.ApplyRaw(image, patch.Offset, patch.Replacement, record: true);
    }

    public void SetComment(ulong address, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            Run("DELETE FROM annotations WHERE addr = $a", ("$a", (long)address));
        else
            Run("INSERT INTO annotations(addr, comment, tag) VALUES($a, $c, NULL) " +
                "ON CONFLICT(addr) DO UPDATE SET comment = excluded.comment WHERE comment IS NOT excluded.comment", ("$a", (long)address), ("$c", text));
    }

    public Dictionary<ulong, string> Comments()
    {
        var comments = new Dictionary<ulong, string>();
        foreach (var row in Query("SELECT addr, comment FROM annotations WHERE comment IS NOT NULL"))
            comments[(ulong)(long)row[0]!] = (string)row[1]!;
        return comments;
    }

    public void SetRename(string original, string? userName)
    {
        string name = userName?.Trim() ?? "";
        if (name.Length == 0 || name == original)
            Run("DELETE FROM renames WHERE original_name = $o", ("$o", original));
        else
            Run("INSERT INTO renames(original_name, user_name) VALUES($o, $u) " +
                "ON CONFLICT(original_name) DO UPDATE SET user_name = excluded.user_name WHERE user_name IS NOT excluded.user_name", ("$o", original), ("$u", name));
    }

    public Dictionary<string, string> Renames()
    {
        var renames = new Dictionary<string, string>();
        foreach (var row in Query("SELECT original_name, user_name FROM renames")) renames[(string)row[0]!] = (string)row[1]!;
        return renames;
    }

    public void SetBookmark(ulong address, string label, string color = DefaultBookmarkColor) =>
        Run("INSERT INTO bookmarks(addr, label, color) VALUES($a, $l, $c) " +
            "ON CONFLICT(addr) DO UPDATE SET label = excluded.label, color = excluded.color",
            ("$a", (long)address), ("$l", label), ("$c", color));

    public bool HasBookmark(ulong address) => Query("SELECT 1 FROM bookmarks WHERE addr = $a", ("$a", (long)address)).Count > 0;

    public void RemoveBookmark(ulong address) => Run("DELETE FROM bookmarks WHERE addr = $a", ("$a", (long)address));

    public List<Bookmark> Bookmarks() =>
        Query("SELECT addr, label, color FROM bookmarks ORDER BY addr")
            .Select(r => new Bookmark((ulong)(long)r[0]!, (string?)r[1] ?? "", (string?)r[2] ?? DefaultBookmarkColor)).ToList();

    public void SetPatch(Patch patch) =>
        Run("INSERT INTO patches(offset, original, replacement) VALUES($o, $orig, $new) " +
            "ON CONFLICT(offset) DO UPDATE SET replacement = excluded.replacement",
            ("$o", patch.Offset), ("$orig", patch.Original), ("$new", patch.Replacement));

    public void RemovePatch(long offset) => Run("DELETE FROM patches WHERE offset = $o", ("$o", offset));

    public List<Patch> Patches() =>
        Query("SELECT offset, original, replacement FROM patches ORDER BY offset")
            .Select(r => new Patch((long)r[0]!, (byte[])r[1]!, (byte[])r[2]!)).ToList();

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT);
        CREATE TABLE IF NOT EXISTS annotations (addr INTEGER PRIMARY KEY, comment TEXT, tag TEXT);
        CREATE TABLE IF NOT EXISTS renames (original_name TEXT PRIMARY KEY, user_name TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS bookmarks (addr INTEGER PRIMARY KEY, label TEXT, color TEXT DEFAULT '#FFD700');
        CREATE TABLE IF NOT EXISTS patches (offset INTEGER PRIMARY KEY, original BLOB NOT NULL, replacement BLOB NOT NULL);
        """;

    private static SqliteConnection Connect(string? path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path ?? ":memory:",
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    private static bool HasMeta(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'meta'";
        if (command.ExecuteScalar() is null) return false;
        command.CommandText = "SELECT 1 FROM meta WHERE key = 'binary_path'";
        return command.ExecuteScalar() is not null;
    }

    private static void Exec(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private void Run(string sql, params (string Name, object Value)[] args)
    {
        using var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, argumentValue) in args) command.Parameters.AddWithValue(name, argumentValue);
        if (command.ExecuteNonQuery() > 0) Changed?.Invoke();
    }

    private List<object?[]> Query(string sql, params (string Name, object Value)[] args)
    {
        using var command = _db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, argumentValue) in args) command.Parameters.AddWithValue(name, argumentValue);
        using var reader = command.ExecuteReader();
        var rows = new List<object?[]>();
        while (reader.Read())
        {
            var row = new object?[reader.FieldCount];
            for (int i = 0; i < row.Length; i++) row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    public string? GetMeta(string key) =>
        Query("SELECT value FROM meta WHERE key = $k", ("$k", key)).FirstOrDefault()?[0] as string;

    public void SetMeta(string key, string value) =>
        Run("INSERT INTO meta(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value WHERE value IS NOT excluded.value",
            ("$k", key), ("$v", value));
}
