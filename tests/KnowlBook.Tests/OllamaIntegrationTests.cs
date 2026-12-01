using KnowlBook.Ai;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.Tests;

/// <summary>
/// Against the real local Ollama (gemma4:e2b + bge-m3). Runs only when KNOWLBOOK_OLLAMA=1, so the normal test run needs no model.
/// </summary>
public class OllamaIntegrationTests
{
    private static bool On => Environment.GetEnvironmentVariable("KNOWLBOOK_OLLAMA") == "1";

    [Fact]
    public async Task Sample_library_is_prepared_by_the_real_local_model()
    {
        if (!On) return;
        using var t = new TempDb();
        Assert.True(SampleLibrary.Seed(t.Store));
        using var client = new OllamaClient(AiSettings.Default);
        var svc = new AiServices(client, t.Store);
        var worker = new BackgroundWorker(t.Store, () => svc);
        worker.Scan();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        int done = await worker.RunAsync(default);
        sw.Stop();
        Assert.Equal(0, worker.Pending);
        var cards = t.Store.Cards();
        Assert.All(cards, c => Assert.True(c.PrincipleForIndex.Length > 0, c.Claim));
        var vec = svc.Vectors();
        Assert.All(cards, c => Assert.True(vec.ContainsKey((c.Id, Aspect.Body))));
        // the games use the vectors; E2 finds the analogy between fire and bailouts among its candidates
        var lib = t.Store.Library(vec);
        var fire = cards.First(c => c.Claim.StartsWith("작은 불"));
        var e2 = Engines.Analogies(lib, [fire]);
        var j = await svc.CompareAsync(fire, cards.First(c => c.Claim.StartsWith("구제금융")), default);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "knowlbook-ollama-check.txt"),
            $"jobs {done} in {sw.Elapsed.TotalSeconds:F1}s\n" + string.Join("\n", cards.Select(c => $"{c.Claim} | draft: {c.PrincipleDraft}")) +
            "\nE2 for fire: " + string.Join(" / ", e2.Select(p => lib.ById[p.BId].Claim + $" ({p.Score:F2}, {p.Why})")) +
            $"\ncompare: {j.StructureA} || {j.StructureB} || {j.Difference} || score {j.Score}");
        Assert.Contains(e2, p => lib.ById[p.BId].Claim.StartsWith("구제금융"));
    }
}
