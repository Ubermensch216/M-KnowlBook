using System.Text.Json.Nodes;
using KnowlBook.Ai;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.Tests;

public sealed class TempDb : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "kb-test-" + Guid.NewGuid().ToString("N"));
    public Db Db { get; }
    public Store Store { get; }
    public DateTime Time { get; set; } = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    public TempDb(string name = "kb.db")
    {
        Directory.CreateDirectory(Dir);
        Db = new Db(Path.Combine(Dir, name)) { Clock = () => Time };
        Store = new Store(Db);
    }

    public Db Open(string name)
    {
        var d = new Db(Path.Combine(Dir, name)) { Clock = () => Time };
        return d;
    }

    public void Tick(double minutes = 1) => Time = Time.AddMinutes(minutes);

    public void Dispose()
    {
        Db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, true); } catch (IOException) { }
    }

    /// <summary>Two books, a card in each, sources with pages.</summary>
    public (string BookA, string BookB, string CardA, string CardB) TwoBooks()
    {
        var s = Store;
        string a = s.AddBook("숲의 책", "가 저자"), b = s.AddBook("금융위기의 책", "나 저자");
        string ea = s.AddExcerpt(a, "작은 불을 막은 숲은 결국 큰 불에 탄다.", "41");
        string eb = s.AddExcerpt(b, "번번이 살려준 은행이 더 큰 청구서를 보낸다.", "210");
        string ca = s.CreateCard(new("claim", "작은 불을 막을수록 큰불이 준비된다", "덤불이 조금씩 타야 할 때 못 타면 연료가 쌓인다", "작은 손실을 막으면 위험이 쌓여 큰 붕괴가 온다", "회복력이 없는 생태계", ""), [new(ea, null)]);
        string cb = s.CreateCard(new("claim", "구제금융은 더 큰 위기를 부른다", "망할 은행을 살리면 위험한 대출이 계속된다", "작은 실패를 막으면 위험이 쌓여 큰 붕괴가 온다", "", ""), [new(eb, null)]);
        return (a, b, ca, cb);
    }
}

/// <summary>A local model that answers from a script and records every call (no network).</summary>
public sealed class FakeAi : ILocalAi
{
    public string Model => "fake-llm";
    public string EmbedModel => "fake-embed";
    public int Chats, Embeds;
    public bool Down;
    public Func<string, JsonObject> Answer { get; set; } = _ => new JsonObject { ["principle"] = "무엇이 쌓이면 무너진다" };

    public Task<JsonObject> ChatJsonAsync(IReadOnlyList<ChatMessage> messages, JsonObject schema, int maxTokens, CancellationToken ct)
    {
        if (Down) throw new AiException(AiFailure.Unreachable, "down");
        Chats++;
        return Task.FromResult(Answer(messages[^1].Content));
    }

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (Down) throw new AiException(AiFailure.Unreachable, "down");
        Embeds += texts.Count;
        return Task.FromResult<IReadOnlyList<float[]>>(texts.Select(Vector).ToList());
    }

    /// <summary>A deterministic bag-of-bigrams vector, so similar texts get similar vectors.</summary>
    public static float[] Vector(string text)
    {
        var v = new float[64];
        foreach (var bg in Text.Bigrams(text)) v[(bg.GetHashCode() & 0x7fffffff) % 64] += 1;
        if (v.All(x => x == 0)) v[0] = 1;
        return OllamaClient.Normalize(v);
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([Model]);
    public Task UnloadAsync(CancellationToken ct) => Task.CompletedTask;
}
