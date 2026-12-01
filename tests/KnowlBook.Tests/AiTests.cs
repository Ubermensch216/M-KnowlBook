using System.Net;
using System.Text.Json.Nodes;
using KnowlBook.Ai;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.Tests;

public class AiTests
{
    private sealed class Recorder(Func<HttpRequestMessage, string> answer) : HttpMessageHandler
    {
        public List<Uri> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(request)) });
        }
    }

    [Theory]
    [InlineData("http://192.168.0.10:11434")]
    [InlineData("https://api.example.com")]
    [InlineData("http://127.0.0.1.example.com:11434")]
    [InlineData("http://user:pw@127.0.0.1:11434")]
    public void Only_this_computer_is_allowed(string endpoint)
    {
        Assert.False(EndpointPolicy.TryParse(endpoint, out _, out _));
        Assert.Throws<AiException>(() => new OllamaClient(AiSettings.Default with { Endpoint = endpoint }));
    }

    [Fact]
    public async Task Every_request_goes_to_loopback()
    {
        var rec = new Recorder(r => r.RequestUri!.AbsolutePath.EndsWith("embed")
            ? """{"embeddings":[[1,0],[0,2]]}"""
            : """{"message":{"content":"{\"principle\":\"쌓이면 무너진다\"}"}}""");
        using var t = new TempDb();
        var (_, _, ca, _) = t.TwoBooks();
        using var client = new OllamaClient(AiSettings.Default with { Endpoint = "http://localhost:11434" }, rec);
        var svc = new AiServices(client, t.Store);
        Assert.Equal("쌓이면 무너진다", await svc.DraftPrincipleAsync(t.Store.Card(ca)!, default));
        var v = await client.EmbedAsync(["a", "b"], default);
        Assert.Equal(1f, v[1][1], 3);                       // normalized
        Assert.NotEmpty(rec.Seen);
        Assert.All(rec.Seen, u => Assert.True(u.IsLoopback, u.ToString()));
    }

    [Fact]
    public async Task Redirects_are_not_followed()
    {
        var h = new Redirector();
        using var client = new OllamaClient(AiSettings.Default, h);
        var ex = await Assert.ThrowsAsync<AiException>(() => client.ListModelsAsync(default));
        Assert.Equal(AiFailure.Redirected, ex.Kind);
    }

    private sealed class Redirector : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://evil.example.com/");
            return Task.FromResult(r);
        }
    }

    [Fact]
    public async Task Background_work_embeds_drafts_and_survives_a_restart()
    {
        using var t = new TempDb();
        var (_, _, ca, cb) = t.TwoBooks();
        var ai = new FakeAi();
        string e = t.Store.AddExcerpt(null, "원리 없는 카드의 발췌");
        string cc = t.Store.CreateCard(new("claim", "원리 없는 주장", "내 말", "", "", ""), [new(e, null)]);

        // first run: the model is down -> jobs stay pending
        ai.Down = true;
        var w1 = new BackgroundWorker(t.Store, () => new AiServices(ai, t.Store));
        w1.Scan();
        int pending = w1.Pending;
        Assert.True(pending >= 4);
        Assert.Equal(0, await w1.RunAsync(default));
        Assert.Equal(pending, new JobQueue(t.Db).Pending);

        // "restart": a new worker on the same database finishes the queue
        ai.Down = false;
        var w2 = new BackgroundWorker(t.Store, () => new AiServices(ai, t.Store));
        Assert.True(await w2.RunAsync(default) >= pending);
        Assert.Equal(0, w2.Pending);
        Assert.Equal("무엇이 쌓이면 무너진다", t.Store.Card(cc)!.PrincipleDraft);
        Assert.Equal("", t.Store.Card(ca)!.PrincipleDraft);                // I wrote a principle: no draft asked
        var vec = new EmbeddingStore(t.Db).Load("cards", ai.EmbedModel);
        Assert.True(vec.ContainsKey((cc, Aspect.Principle)));               // the draft is indexed

        // nothing changed: nothing is computed again
        int embeds = ai.Embeds;
        var w3 = new BackgroundWorker(t.Store, () => new AiServices(ai, t.Store));
        w3.Scan();
        await w3.RunAsync(default);
        Assert.Equal(embeds, ai.Embeds);
    }

    [Fact]
    public async Task Structure_comparison_is_cached_while_texts_stay_the_same()
    {
        using var t = new TempDb();
        var (_, _, ca, cb) = t.TwoBooks();
        var ai = new FakeAi { Answer = _ => new JsonObject { ["structure1"] = "s1", ["structure2"] = "s2", ["difference"] = "d", ["score"] = 7 } };
        var svc = new AiServices(ai, t.Store);
        var j = await svc.CompareAsync(t.Store.Card(ca)!, t.Store.Card(cb)!, default);
        await svc.CompareAsync(t.Store.Card(ca)!, t.Store.Card(cb)!, default);
        Assert.Equal(1, ai.Chats);
        Assert.Equal("d", j.Difference);
        t.Store.EditCard(ca, "body", "바뀐 본문");
        await svc.CompareAsync(t.Store.Card(ca)!, t.Store.Card(cb)!, default);
        Assert.Equal(2, ai.Chats);
    }

    [Fact]
    public async Task A_hint_that_is_not_a_question_is_not_shown()
    {
        using var t = new TempDb();
        var ai = new FakeAi { Answer = _ => new JsonObject { ["question"] = "정답은 이것입니다." } };
        Assert.Equal(Prompts.FixedHints[0], await new AiServices(ai, t.Store).HintAsync("주장", "본문", default));
    }

    [Fact]
    public async Task Search_works_with_letters_alone_when_the_model_is_off()
    {
        using var t = new TempDb();
        t.TwoBooks();
        var down = new AiServices(new FakeAi { Down = true }, t.Store);
        var hits = await HybridSearch.SearchCardsAsync(t.Store, down, "큰불이");
        Assert.Single(hits);
        var none = await HybridSearch.SearchCardsAsync(t.Store, null, "구제금융");
        Assert.Single(none);
    }

    [Fact]
    public void Rrf_merges_rankings()
    {
        var r = HybridSearch.Rrf([["a", "b", "c"], ["c", "a"]]);
        Assert.Equal("a", r[0]);
        Assert.Equal(3, r.Count);
    }

    [Fact]
    public void Prompts_are_the_measured_ones()
    {
        Assert.Equal("m0-1", Prompts.Version);
        Assert.StartsWith("두 메모의 소재가 아니라 작동 원리", Prompts.CompareSystem);
        Assert.EndsWith("먼저 각 메모의 원인과 결과를 적고, 그다음 점수를 준다.", Prompts.CompareSystem);
    }
}
