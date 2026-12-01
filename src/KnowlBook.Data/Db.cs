using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace KnowlBook.Data;

/// <summary>
/// The database. Every write to a user table goes through <see cref="Upsert"/>, which writes the row and one <c>changes</c> row per field
/// in the same transaction (D10). Replaying the changes into an empty database gives the same user tables, which is what phone sync (M8)
/// will build on. Indexes that can be rebuilt (embeddings, full-text) and device-local state (drafts, jobs) are not logged.
/// </summary>
public sealed class Db : IDisposable
{
    /// <summary>User tables and their columns (besides <c>id</c>). Order matters only for readability.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Tables = new Dictionary<string, string[]>
    {
        ["books"] = ["isbn13", "title", "authors", "publisher", "pub_date", "category", "status", "started_on", "finished_on", "changed_mind", "graduated_at", "created_at", "updated_at", "deleted_at",
                      "translators", "description", "cover_path", "cover_url"],
        ["excerpts"] = ["book_id", "text", "page", "chapter", "source", "created_at", "updated_at", "archived_at", "deleted_at"],
        ["thoughts"] = ["book_id", "excerpt_id", "kind", "text", "page", "created_at", "updated_at", "archived_at", "deleted_at"],
        ["cards"] = ["kind", "claim", "body", "principle", "principle_draft", "limits", "relation_to_me", "created_at", "updated_at", "archived_at", "deleted_at"],
        ["card_sources"] = ["card_id", "excerpt_id", "thought_id", "book_id", "created_at", "deleted_at"],
        ["field_author"] = ["entity", "entity_id", "field", "author", "model", "updated_at"],
        ["revisions"] = ["entity", "entity_id", "field", "old", "new", "reason", "created_at"],
        ["links"] = ["a_id", "b_id", "relation", "reason", "breaks_at", "origin", "created_at", "updated_at", "deleted_at"],
        ["insights"] = ["kind", "claim", "body", "novelty", "author", "created_at", "updated_at", "deleted_at"],
        ["insight_sources"] = ["insight_id", "card_id", "deleted_at"],
        ["suggestions"] = ["engine", "a_id", "b_id", "score", "why", "day", "shown_at", "my_answer", "differs", "novelty", "ai_opened_at", "outcome", "reject_reason", "decided_at"],
        ["questions"] = ["text", "position", "active", "created_at", "deleted_at"],
        ["question_hits"] = ["question_id", "card_id", "score", "verdict", "created_at"],
        ["recall_items"] = ["entity", "entity_id", "prompt", "stability", "difficulty", "reps", "lapses", "last_review", "due_at", "deleted_at"],
        ["recall_log"] = ["item_id", "grade", "answer", "reviewed_at"],
        ["practices"] = ["entity", "entity_id", "if_text", "then_text", "check_on", "status", "created_at", "deleted_at"],
        ["reflections"] = ["practice_id", "result", "what_changed", "created_at"],
        ["chapters"] = ["title", "position", "outline", "body", "locked", "created_at", "updated_at", "deleted_at"],
        ["chapter_items"] = ["chapter_id", "entity", "entity_id", "position", "deleted_at"],
        ["issues"] = ["week_start", "body", "note", "created_at"],
        ["devices"] = ["name", "created_at"],
    };

    /// <summary>Card and insight sentences whose earlier versions are kept as "생각의 변화".</summary>
    private static readonly Dictionary<string, string[]> Revised = new()
    {
        ["cards"] = ["claim", "body", "principle", "limits", "relation_to_me"],
        ["insights"] = ["claim", "body", "novelty"],
    };

    public const int SchemaVersion = 1;

    private readonly SqliteConnection _c;
    /// <summary>One connection shared by the screens and the background AI worker: every use takes this (re-entrant) lock, and a transaction holds it to the end.</summary>
    private readonly object _sync = new();
    private SqliteTransaction? _tx;
    public string Path { get; }
    public string DeviceId { get; private set; } = "";
    public bool HasTrigram { get; private set; }
    /// <summary>When false, writes go to the tables only (used while replaying or restoring).</summary>
    public bool Logging { get; set; } = true;
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public static string Now(DateTime t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
    public string NowText => Now(Clock());

    public Db(string path)
    {
        Path = path;
        if (path != ":memory:") Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        _c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _c.Open();
        Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=OFF;");
        Migrate();
    }

    private void Migrate()
    {
        foreach (var (t, cols) in Tables)
        {
            Exec($"CREATE TABLE IF NOT EXISTS {t} (id TEXT PRIMARY KEY, {string.Join(", ", cols)})");
            var have = Rows($"PRAGMA table_info({t})").Select(r => (string)r["name"]!).ToHashSet();
            foreach (var c in cols.Where(c => !have.Contains(c))) Exec($"ALTER TABLE {t} ADD COLUMN {c}");      // forward-compatible additions
        }
        Exec("""
            CREATE TABLE IF NOT EXISTS changes (seq INTEGER PRIMARY KEY AUTOINCREMENT, device_id TEXT, entity TEXT, entity_id TEXT, field TEXT, value TEXT, at TEXT);
            CREATE TABLE IF NOT EXISTS app_meta (key TEXT PRIMARY KEY, value TEXT);
            CREATE TABLE IF NOT EXISTS drafts (book_id TEXT PRIMARY KEY, text TEXT, page TEXT, updated_at TEXT);
            CREATE TABLE IF NOT EXISTS embeddings (entity TEXT, entity_id TEXT, aspect TEXT, model TEXT, dim INTEGER, vec BLOB, content_hash TEXT,
                PRIMARY KEY (entity, entity_id, aspect, model));
            CREATE TABLE IF NOT EXISTS pair_judgments (a_id TEXT, b_id TEXT, a_hash TEXT, b_hash TEXT, model TEXT, prompt_version TEXT, score INTEGER,
                structure_a TEXT, structure_b TEXT, difference TEXT, judged_at TEXT, PRIMARY KEY (a_id, b_id, model, prompt_version));
            CREATE TABLE IF NOT EXISTS ai_jobs (id TEXT PRIMARY KEY, purpose TEXT, entity_id TEXT, state TEXT, attempts INTEGER, model TEXT, elapsed_ms INTEGER, error TEXT, created_at TEXT);
            CREATE INDEX IF NOT EXISTS ix_excerpts_book ON excerpts(book_id);
            CREATE INDEX IF NOT EXISTS ix_sources_card ON card_sources(card_id);
            CREATE INDEX IF NOT EXISTS ix_links_a ON links(a_id);
            CREATE INDEX IF NOT EXISTS ix_links_b ON links(b_id);
            CREATE INDEX IF NOT EXISTS ix_jobs_state ON ai_jobs(state);
            """);
        try
        {
            Exec("CREATE VIRTUAL TABLE IF NOT EXISTS fts_cards USING fts5(card_id UNINDEXED, text, tokenize='trigram')");
            Exec("CREATE VIRTUAL TABLE IF NOT EXISTS fts_excerpts USING fts5(excerpt_id UNINDEXED, text, tokenize='trigram')");
            HasTrigram = true;
        }
        catch (SqliteException) { HasTrigram = false; }

        DeviceId = Meta("device_id") ?? "";
        if (DeviceId.Length == 0)
        {
            DeviceId = Core.Ids.New();
            SetMeta("device_id", DeviceId);
        }
        SetMeta("schema_version", SchemaVersion.ToString(CultureInfo.InvariantCulture));
    }

    // ───────────────────────── low level

    private SqliteCommand Cmd(string sql, object?[] args)
    {
        var cmd = _c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = _tx;
        for (int i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + i, args[i] ?? DBNull.Value);
        return cmd;
    }

    public int Exec(string sql, params object?[] args)
    {
        lock (_sync)
        {
            using var cmd = Cmd(sql, args);
            return cmd.ExecuteNonQuery();
        }
    }

    public object? Scalar(string sql, params object?[] args)
    {
        lock (_sync)
        {
            using var cmd = Cmd(sql, args);
            var v = cmd.ExecuteScalar();
            return v is DBNull ? null : v;
        }
    }

    public List<Dictionary<string, object?>> Rows(string sql, params object?[] args)
    {
        lock (_sync) return RowsLocked(sql, args);
    }

    private List<Dictionary<string, object?>> RowsLocked(string sql, object?[] args)
    {
        using var cmd = Cmd(sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var row = new Dictionary<string, object?>(r.FieldCount);
            for (int i = 0; i < r.FieldCount; i++) row[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(row);
        }
        return list;
    }

    /// <summary>Runs <paramref name="work"/> in one transaction (nested calls join the outer one).</summary>
    public T Tx<T>(Func<T> work)
    {
        lock (_sync) return TxLocked(work);
    }

    private T TxLocked<T>(Func<T> work)
    {
        if (_tx is not null) return work();
        _tx = _c.BeginTransaction();
        try
        {
            var result = work();
            _tx.Commit();
            return result;
        }
        catch
        {
            _tx.Rollback();
            throw;
        }
        finally
        {
            _tx.Dispose();
            _tx = null;
        }
    }

    public void Tx(Action work) => Tx(() => { work(); return 0; });

    public string? Meta(string key) => Scalar("SELECT value FROM app_meta WHERE key=$0", key) as string;
    public void SetMeta(string key, string? value) => Exec("INSERT INTO app_meta(key,value) VALUES($0,$1) ON CONFLICT(key) DO UPDATE SET value=excluded.value", key, value);

    // ───────────────────────── the one write path

    /// <summary>
    /// Inserts or updates one row of a user table and logs each field that actually changed. Unknown tables or columns throw, so a typo
    /// can never write something the change log would not replay.
    /// </summary>
    public void Upsert(string table, string id, IReadOnlyDictionary<string, object?> fields, string reason = "")
    {
        if (!Tables.TryGetValue(table, out var cols)) throw new ArgumentException("unknown table " + table);
        foreach (var f in fields.Keys) if (!cols.Contains(f)) throw new ArgumentException($"unknown column {table}.{f}");
        Tx(() =>
        {
            var old = Rows($"SELECT * FROM {table} WHERE id=$0", id).FirstOrDefault();
            if (old is null) Exec($"INSERT INTO {table}(id) VALUES($0)", id);
            string at = NowText;
            foreach (var (field, raw) in fields)
            {
                object? value = Normalize(raw);
                object? before = old?[field];
                if (old is not null && Same(before, value)) continue;
                Exec($"UPDATE {table} SET {field}=$0 WHERE id=$1", value, id);
                if (!Logging) continue;
                Exec("INSERT INTO changes(device_id,entity,entity_id,field,value,at) VALUES($0,$1,$2,$3,$4,$5)",
                    DeviceId, table, id, field, JsonSerializer.Serialize(value), at);
                if (old is not null && Revised.TryGetValue(table, out var rv) && rv.Contains(field) && before is string b && b.Length > 0)
                    Upsert("revisions", Core.Ids.New(), new Dictionary<string, object?>
                    {
                        ["entity"] = table, ["entity_id"] = id, ["field"] = field, ["old"] = b, ["new"] = value, ["reason"] = reason, ["created_at"] = at,
                    });
            }
            if (old is null && Logging && fields.Count == 0)
                Exec("INSERT INTO changes(device_id,entity,entity_id,field,value,at) VALUES($0,$1,$2,NULL,NULL,$3)", DeviceId, table, id, at);
            AfterWrite(table, id);
        });
    }

    public void Upsert(string table, string id, params (string Field, object? Value)[] fields) =>
        Upsert(table, id, fields.ToDictionary(f => f.Field, f => f.Value));

    /// <summary>Deletion only marks the row (trash for 30 days); the change log carries it like any other field.</summary>
    public void SoftDelete(string table, string id) => Upsert(table, id, ("deleted_at", NowText));

    private static object? Normalize(object? v) => v switch
    {
        null => null,
        bool b => b ? 1L : 0L,
        int i => (long)i,
        long l => l,
        float f => (double)f,
        double d => d,
        DateTime t => Now(t),
        string s => s,
        _ => Convert.ToString(v, CultureInfo.InvariantCulture),
    };

    private static bool Same(object? a, object? b) => (a, b) switch
    {
        (null, null) => true,
        (null, _) or (_, null) => false,
        (long x, long y) => x == y,
        (double x, double y) => x.Equals(y),
        (long x, double y) => x == y,
        (double x, long y) => x == y,
        _ => Equals(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture)),
    };

    private void AfterWrite(string table, string id)
    {
        if (!HasTrigram) return;
        if (table == "cards")
        {
            Exec("DELETE FROM fts_cards WHERE card_id=$0", id);
            var r = Rows("SELECT claim,body,principle,limits,relation_to_me,deleted_at FROM cards WHERE id=$0", id).Single();
            if (r["deleted_at"] is null)
                Exec("INSERT INTO fts_cards(card_id,text) VALUES($0,$1)", id, string.Join("\n", new[] { "claim", "body", "principle", "limits", "relation_to_me" }.Select(k => r[k] as string ?? "")));
        }
        else if (table == "excerpts")
        {
            Exec("DELETE FROM fts_excerpts WHERE excerpt_id=$0", id);
            var r = Rows("SELECT text,deleted_at FROM excerpts WHERE id=$0", id).Single();
            if (r["deleted_at"] is null) Exec("INSERT INTO fts_excerpts(excerpt_id,text) VALUES($0,$1)", id, r["text"] as string ?? "");
        }
    }

    public void RebuildFullText()
    {
        if (!HasTrigram) return;
        Tx(() =>
        {
            Exec("DELETE FROM fts_cards; DELETE FROM fts_excerpts;");
            foreach (var r in Rows("SELECT id FROM cards")) AfterWrite("cards", (string)r["id"]!);
            foreach (var r in Rows("SELECT id FROM excerpts")) AfterWrite("excerpts", (string)r["id"]!);
        });
    }

    // ───────────────────────── change log

    public sealed record Change(long Seq, string DeviceId, string Entity, string EntityId, string? Field, string? Value, string At);

    public List<Change> Changes(long afterSeq = 0) =>
        Rows("SELECT * FROM changes WHERE seq>$0 ORDER BY seq", afterSeq).Select(r => new Change((long)r["seq"]!, (string)r["device_id"]!,
            (string)r["entity"]!, (string)r["entity_id"]!, r["field"] as string, r["value"] as string, (string)r["at"]!)).ToList();

    /// <summary>Applies another database's changes to this one, in order, without logging them again.</summary>
    public void Replay(IEnumerable<Change> changes)
    {
        bool logging = Logging;
        Logging = false;
        try
        {
            Tx(() =>
            {
                foreach (var ch in changes)
                {
                    var fields = new Dictionary<string, object?>();
                    if (ch.Field is not null) fields[ch.Field] = ch.Value is null ? null : FromJson(ch.Value);
                    Upsert(ch.Entity, ch.EntityId, fields);
                }
            });
        }
        finally { Logging = logging; }
    }

    private static object? FromJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        return e.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.TryGetInt64(out long l) ? l : e.GetDouble(),
            JsonValueKind.True => 1L,
            JsonValueKind.False => 0L,
            _ => e.GetRawText(),
        };
    }

    /// <summary>All user tables as text, for comparing two databases (replay and restore tests).</summary>
    public string Snapshot()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (t, cols) in Tables.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (t is "devices") continue;
            sb.Append("## ").AppendLine(t);
            foreach (var r in Rows($"SELECT id, {string.Join(",", cols)} FROM {t} ORDER BY id"))
                sb.AppendLine(string.Join("\u001f", r.Select(kv => kv.Key + "=" + Convert.ToString(kv.Value, CultureInfo.InvariantCulture))));
        }
        return sb.ToString();
    }

    // ───────────────────────── backup

    /// <summary>A consistent copy through SQLite's backup API; keeps the newest <paramref name="keep"/> files.</summary>
    public string Backup(string dir, int keep = 14)
    {
        Directory.CreateDirectory(dir);
        string file = System.IO.Path.Combine(dir, $"knowlbook-{Clock():yyyyMMdd-HHmmss}.db");
        lock (_sync)
        {
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
            dest.Open();
            _c.BackupDatabase(dest);
        }
        foreach (var old in Directory.GetFiles(dir, "knowlbook-*.db").OrderByDescending(f => f, StringComparer.Ordinal).Skip(keep)) File.Delete(old);
        return file;
    }

    public void Dispose()
    {
        _tx?.Dispose();
        _c.Dispose();
    }
}
