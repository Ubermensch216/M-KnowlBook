using System.Diagnostics;
using System.Text.Json.Nodes;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.Ai;

/// <summary>
/// Prompts are managed like code (구현 계획 4.4): the text below is the one measured in M0 (poc3, byte for byte) and its version is
/// stored with every result. Card text is passed as material inside the user turn, never as an instruction.
/// </summary>
public static class Prompts
{
    public const string Version = "m0-1";

    public const string PrincipleSystem = "너는 메모에서 분야와 무관한 작동 원리를 뽑는다. 원문에 나온 사물·직업·분야 이름을 쓰지 말고, '무엇이 어떻게 되면 어떤 결과가 생긴다'는 추상적 인과 구조를 한국어 한 문장으로 쓴다.";

    public static readonly (string User, string Principle)[] PrincipleShots =
    [
        ("배는 무거운 짐을 바닥에 실어야 파도에 뒤집히지 않는다.", "무게 중심을 낮추면 외부의 흔들림에도 안정을 유지한다"),
        ("창업 초기에 고정비를 낮춘 회사가 불황을 넘겼다.", "고정된 부담을 낮추면 외부의 충격에도 안정을 유지한다"),
        ("오래 쓰지 않은 외국어는 입에서 나오지 않는다.", "쓰지 않는 능력은 점차 사라진다"),
    ];

    public const string CompareSystem = "두 메모의 소재가 아니라 작동 원리(인과 구조)를 비교한다. 원리가 같으면 10, 소재만 같거나 무관하면 0에 가깝게 0~10 정수를 준다. 먼저 각 메모의 원인과 결과를 적고, 그다음 점수를 준다.";

    public const string HintSystem = "너는 독서 코치다. 답이나 요약을 주지 않는다. 사용자가 쓴 카드를 보고, 그가 스스로 더 깊이 생각하게 만드는 질문 하나만 한국어로 묻는다. 질문은 물음표로 끝난다.";

    /// <summary>The fixed questions shown before any model is asked (기획서 3절 ②).</summary>
    public static readonly string[] FixedHints =
    [
        "무엇이 원인이고 무엇이 결과인가요?",
        "이 말이 틀리는 경우는요?",
        "분야 이름을 빼면 어떤 원리가 남나요?",
        "내 일이나 삶에서 이 장면을 본 적이 있나요?",
        "저자는 무엇을 근거로 이렇게 말하나요?",
    ];

    public static JsonObject Obj(params string[] stringFields)
    {
        var props = new JsonObject();
        foreach (var f in stringFields) props[f] = f == "score" ? new JsonObject { ["type"] = "integer" } : new JsonObject { ["type"] = "string" };
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray(stringFields.Select(f => (JsonNode)JsonValue.Create(f)!).ToArray()) };
    }
}

/// <summary>What the local model is asked to do: drafts and opinions only, never a verdict (기획서 9절).</summary>
public sealed class AiServices(ILocalAi ai, Store store)
{
    public ILocalAi Ai => ai;
    private readonly EmbeddingStore _emb = new(store.Db);
    private readonly JudgmentStore _judgments = new(store.Db);

    public async Task<string> DraftPrincipleAsync(Card c, CancellationToken ct)
    {
        var msgs = new List<ChatMessage> { new("system", Prompts.PrincipleSystem) };
        foreach (var (u, p) in Prompts.PrincipleShots)
        {
            msgs.Add(new("user", u));
            msgs.Add(new("assistant", "{\"principle\": \"" + p + "\"}"));      // json.dumps(ensure_ascii=False) as in poc3
        }
        msgs.Add(new("user", (c.Claim + " " + c.Body).Trim()));
        var json = await ai.ChatJsonAsync(msgs, Prompts.Obj("principle"), 200, ct);
        string text = (json["principle"] as JsonValue)?.GetValue<string>()?.Trim() ?? "";
        if (text.Length == 0) throw new AiException(AiFailure.BadResponse, "원리 초안이 비어 있습니다.");
        return text;
    }

    /// <summary>
    /// Game step ②, shown only on request: the model writes both structures and the difference first, then a score that is stored but never
    /// shown (구현 계획 4.4). Cached while both texts stay the same.
    /// </summary>
    public async Task<JudgmentStore.Judgment> CompareAsync(Card a, Card b, CancellationToken ct)
    {
        string ta = (a.Claim + " " + a.Body).Trim(), tb = (b.Claim + " " + b.Body).Trim();
        string ha = Text.Hash(ta), hb = Text.Hash(tb);
        if (_judgments.Get(a.Id, b.Id, ha, hb, ai.Model, Prompts.Version) is { } cached) return cached;
        var json = await ai.ChatJsonAsync([new("system", Prompts.CompareSystem), new("user", $"메모1: {ta}\n메모2: {tb}")],
            Prompts.Obj("structure1", "structure2", "difference", "score"), 400, ct);
        string S(string k) => (json[k] as JsonValue)?.ToString() ?? "";
        int score = json["score"] is JsonValue v && v.TryGetValue<int>(out int i) ? i : 0;
        var j = new JudgmentStore.Judgment(S("structure1"), S("structure2"), S("difference"), score);
        _judgments.Save(a.Id, b.Id, ha, hb, ai.Model, Prompts.Version, j);
        return j;
    }

    public async Task<string> HintAsync(string claim, string body, CancellationToken ct)
    {
        var json = await ai.ChatJsonAsync([new("system", Prompts.HintSystem), new("user", $"카드의 주장: {claim}\n내 말로 쓴 것: {body}")], Prompts.Obj("question"), 120, ct);
        string q = (json["question"] as JsonValue)?.ToString().Trim() ?? "";
        return q.EndsWith('?') ? q : Prompts.FixedHints[0];      // a model that answers instead of asking is not shown
    }

    /// <summary>Embeds the aspects of a card whose text changed since the last time (incremental, keyed by content hash).</summary>
    public async Task<int> EmbedCardAsync(Card c, CancellationToken ct)
    {
        var todo = new List<(string Aspect, string Text, string Hash)>();
        foreach (var aspect in new[] { Aspect.Body, Aspect.Principle, Aspect.Limits, Aspect.Claim })
        {
            string text = Engines.TextOf(c, aspect);
            if (text.Length == 0) { _emb.Remove("cards", c.Id, aspect); continue; }
            string hash = Text.Hash(text);
            if (!_emb.Fresh("cards", c.Id, aspect, ai.EmbedModel, hash)) todo.Add((aspect, text, hash));
        }
        if (todo.Count == 0) return 0;
        var vecs = await ai.EmbedAsync(todo.Select(t => t.Text).ToList(), ct);
        for (int i = 0; i < todo.Count; i++) _emb.Save("cards", c.Id, todo[i].Aspect, ai.EmbedModel, vecs[i], todo[i].Hash);
        return todo.Count;
    }

    public async Task<float[]> EmbedTextAsync(string text, CancellationToken ct) => (await ai.EmbedAsync([text], ct))[0];

    public Dictionary<(string Id, string Aspect), float[]> Vectors() => _emb.Load("cards", ai.EmbedModel);
}

/// <summary>
/// The background queue (구현 계획 4.6): embeddings and principle drafts of new or changed cards. Yields while the user types, survives a
/// restart through <see cref="JobQueue"/>, and unloads the model when the queue is empty.
/// </summary>
public sealed class BackgroundWorker(Store store, Func<AiServices?> services)
{
    public const string Embed = "embed", Principle = "principle";
    private readonly JobQueue _queue = new(store.Db);
    private readonly SemaphoreSlim _gate = new(1, 1);
    public Func<bool> UserBusy { get; set; } = () => false;
    public event Action<string>? Status;
    public int Pending => _queue.Pending;

    public void CardChanged(string cardId)
    {
        _queue.Enqueue(Embed, cardId);
        var c = store.Card(cardId);
        if (c is not null && c.Principle.Length == 0 && c.PrincipleDraft.Length == 0) _queue.Enqueue(Principle, cardId);
    }

    /// <summary>On start: anything whose embedding is missing or stale, and cards with neither my principle nor a draft.</summary>
    public void Scan()
    {
        var svc = services();
        if (svc is null) return;
        var emb = new EmbeddingStore(store.Db);
        foreach (var c in store.Cards())
        {
            string body = Engines.TextOf(c, Aspect.Body);
            if (!emb.Fresh("cards", c.Id, Aspect.Body, svc.Ai.EmbedModel, Text.Hash(body))) _queue.Enqueue(Embed, c.Id);
            else if (c.PrincipleForIndex.Length > 0 && !emb.Fresh("cards", c.Id, Aspect.Principle, svc.Ai.EmbedModel, Text.Hash(c.PrincipleForIndex))) _queue.Enqueue(Embed, c.Id);
            if (c.Principle.Length == 0 && c.PrincipleDraft.Length == 0) _queue.Enqueue(Principle, c.Id);
        }
    }

    /// <summary>Works through the queue until it is empty or <paramref name="ct"/> stops it; one job at a time.</summary>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct)) return 0;
        int done = 0;
        try
        {
            var svc = services();
            if (svc is null) return 0;
            while (!ct.IsCancellationRequested)
            {
                if (UserBusy()) { await Task.Delay(1000, ct); continue; }
                var job = _queue.Next();
                if (job is null) break;
                var sw = Stopwatch.StartNew();
                try
                {
                    var card = store.Card(job.EntityId);
                    if (card is not null)
                    {
                        if (job.Purpose == Embed) await svc.EmbedCardAsync(card, ct);
                        else if (job.Purpose == Principle && card.Principle.Length == 0)
                        {
                            store.SetPrincipleDraft(card.Id, await svc.DraftPrincipleAsync(card, ct), svc.Ai.Model);
                            _queue.Enqueue(Embed, card.Id);      // the draft is an index too
                        }
                    }
                    _queue.Done(job.Id, svc.Ai.Model, sw.ElapsedMilliseconds);
                    done++;
                    Status?.Invoke($"AI 준비: {done}건 완료, {_queue.Pending}건 남음");
                }
                catch (AiException ex) when (ex.Kind is AiFailure.Unreachable or AiFailure.NotConfigured)
                {
                    Status?.Invoke("AI 준비 멈춤: " + ex.Message);
                    break;                                      // keep the job pending; Ollama may come back
                }
                catch (AiException ex) { _queue.Fail(job.Id, ex.Message); }
            }
            if (done > 0) { _queue.ClearFinished(); try { await svc.Ai.UnloadAsync(CancellationToken.None); } catch (AiException) { } }
            return done;
        }
        catch (OperationCanceledException) { return done; }
        finally { _gate.Release(); }
    }
}

/// <summary>Letters + meaning, merged by reciprocal rank fusion (k = 60). Works with letters alone when no model is running.</summary>
public static class HybridSearch
{
    public static List<string> Rrf(IEnumerable<IReadOnlyList<string>> rankings, int k = 60)
    {
        var score = new Dictionary<string, double>();
        foreach (var list in rankings)
            for (int i = 0; i < list.Count; i++) score[list[i]] = score.GetValueOrDefault(list[i]) + 1.0 / (k + i + 1);
        return score.OrderByDescending(kv => kv.Value).Select(kv => kv.Key).ToList();
    }

    public static async Task<List<Card>> SearchCardsAsync(Store store, AiServices? ai, string query, int limit = 30, CancellationToken ct = default)
    {
        var cards = store.Cards().ToDictionary(c => c.Id);
        var letters = store.SearchText(query, 100).Where(r => r.Kind == "card").Select(r => r.Id).ToList();
        var rankings = new List<IReadOnlyList<string>> { letters };
        if (ai is not null && query.Trim().Length > 0)
        {
            try
            {
                var q = await ai.EmbedTextAsync(query, ct);
                var vecs = ai.Vectors();
                rankings.Add(cards.Keys.Where(id => vecs.ContainsKey((id, Aspect.Body)))
                    .OrderByDescending(id => Text.Dot(q, vecs[(id, Aspect.Body)])).Take(100).ToList());
            }
            catch (AiException) { }                             // meaning search is optional: letters still work (M2 완료 조건)
        }
        return Rrf(rankings).Where(cards.ContainsKey).Take(limit).Select(id => cards[id]).ToList();
    }
}
