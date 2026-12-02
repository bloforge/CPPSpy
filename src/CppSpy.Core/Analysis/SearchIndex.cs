using CppSpy.Core.Arch;
using Microsoft.Data.Sqlite;

namespace CppSpy.Core.Analysis;

public enum HitKind { Symbol, String, Instruction, Comment }

public sealed record SearchHit(HitKind Kind, ulong Addr, string Text);

public sealed class SearchIndex : IDisposable
{
    private readonly SqliteConnection _db;

    public SearchIndex()
    {
        _db = new SqliteConnection("Data Source=:memory:");
        _db.Open();
        using var command = _db.CreateCommand();
        command.CommandText = "CREATE VIRTUAL TABLE idx USING fts5(kind UNINDEXED, addr UNINDEXED, text, tokenize='trigram');";
        command.ExecuteNonQuery();
    }

    public bool InstructionsIndexed { get; private set; }

    public void Build(BinaryImage image, bool includeInstructions = true, CancellationToken cancellationToken = default)
    {
        lock (_db)
        {
            using var transaction = _db.BeginTransaction();
            using var command = Prepare(transaction);

            foreach (var function in image.Functions)
            {
                Insert(command, HitKind.Symbol, function.Addr, function.DisplayName);
                if (function.UserName is not null || function.Demangled is not null) Insert(command, HitKind.Symbol, function.Addr, function.Name);
                foreach (string alias in function.Aliases) Insert(command, HitKind.Symbol, function.Addr, alias);
            }
            foreach (var import in image.Imports) Insert(command, HitKind.Symbol, import.PltAddr, import.DisplayName);
            foreach (var detectedString in image.Strings) Insert(command, HitKind.String, detectedString.Addr, detectedString.Text);
            foreach (var (address, text) in image.Comments) Insert(command, HitKind.Comment, address, text);

            if (includeInstructions)
            {
                foreach (var indexedFunction in image.Functions)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (indexedFunction.IsPlt || indexedFunction.Size == 0) continue;
                    if (image.ReadAt(indexedFunction.Addr, (int)Math.Min(indexedFunction.Size, int.MaxValue)) is not { } memory) continue;
                    foreach (var instruction in Arm64Disassembler.Disassemble(memory.Span, indexedFunction.Addr))
                        Insert(command, HitKind.Instruction, instruction.Addr, $"{instruction.Mnemonic} {instruction.OpStr}");
                }
                InstructionsIndexed = true;
            }
            transaction.Commit();
        }
    }

    public void Add(HitKind kind, ulong address, string text)
    {
        lock (_db)
        {
            using var command = Prepare(null);
            Insert(command, kind, address, text);
        }
    }

    public List<SearchHit> Search(string query, ISet<HitKind>? kinds = null, int limit = 500)
    {
        query = query.Trim();
        var hits = new List<SearchHit>();
        if (query.Length == 0) return hits;

        lock (_db)
        {
            using var command = _db.CreateCommand();
            string filter = kinds is { Count: > 0 } ? " AND kind IN (" + string.Join(",", kinds.Select(k => (int)k)) + ")" : "";
            if (query.Length >= 3)
            {
                command.CommandText = $"SELECT kind, addr, text FROM idx WHERE text MATCH $q{filter} ORDER BY rank LIMIT $n";
                command.Parameters.AddWithValue("$q", "\"" + query.Replace("\"", "\"\"") + "\"");
            }
            else
            {
                command.CommandText = $"SELECT kind, addr, text FROM idx WHERE text LIKE $q ESCAPE '\\'{filter} LIMIT $n";
                command.Parameters.AddWithValue("$q", "%" + query.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%");
            }
            command.Parameters.AddWithValue("$n", limit);

            using var reader = command.ExecuteReader();
            while (reader.Read())
                hits.Add(new SearchHit((HitKind)Convert.ToInt32(reader.GetValue(0)), (ulong)Convert.ToInt64(reader.GetValue(1)), reader.GetString(2)));
        }
        return hits;
    }

    public void Dispose() => _db.Dispose();

    private SqliteCommand Prepare(SqliteTransaction? transaction)
    {
        var command = _db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO idx(kind, addr, text) VALUES($k, $a, $t)";
        command.Parameters.Add("$k", SqliteType.Integer);
        command.Parameters.Add("$a", SqliteType.Integer);
        command.Parameters.Add("$t", SqliteType.Text);
        return command;
    }

    private static void Insert(SqliteCommand command, HitKind kind, ulong address, string text)
    {
        if (text.Length == 0) return;
        command.Parameters["$k"].Value = (int)kind;
        command.Parameters["$a"].Value = (long)address;
        command.Parameters["$t"].Value = text;
        command.ExecuteNonQuery();
    }
}
