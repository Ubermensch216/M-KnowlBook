using KnowlBook.Core;

namespace KnowlBook.Tests;

public class EntryParserTests
{
    [Fact]
    public void First_character_decides_the_kind_and_thoughts_hang_on_the_excerpt_above()
    {
        var p = EntryParser.Parse(["> 작은 불을 막은 숲은 결국 큰 불에 탄다. p.41", "! 우리 팀도 사소한 이슈를 덮었다", "? 일부러 작은 실패를 만들어야 하나?", "x 반대로 생각하면", "~ 백신", "= 다음 회의에서"]);
        Assert.Equal([PieceKind.Excerpt, PieceKind.Insight, PieceKind.Question, PieceKind.Objection, PieceKind.Association, PieceKind.Application], p.Select(x => x.Kind));
        Assert.Equal("작은 불을 막은 숲은 결국 큰 불에 탄다.", p[0].Text);
        Assert.All(p, x => Assert.Equal("41", x.Page));                    // the page carries over
        Assert.All(p.Skip(1), x => Assert.Equal(0, x.AttachTo));
    }

    [Fact]
    public void Lines_without_a_mark_are_excerpts_and_words_starting_with_x_stay_text()
    {
        var p = EntryParser.Parse(["xenon is a gas", "그냥 문장 42쪽", "다음 문장"], "10");
        Assert.All(p, x => Assert.Equal(PieceKind.Excerpt, x.Kind));
        Assert.Equal("xenon is a gas", p[0].Text);
        Assert.Equal(["10", "42", "42"], p.Select(x => x.Page));
        Assert.Equal("그냥 문장", p[1].Text);
    }

    [Fact]
    public void Pasted_paragraphs_split_on_blank_lines_and_join_broken_lines()
    {
        var p = EntryParser.SplitPaste("첫 문단은\n두 줄로 끊겼다.\n\n\n둘째 문단 p.7\n\n! 생각");
        Assert.Equal(3, p.Count);
        Assert.Equal("첫 문단은 두 줄로 끊겼다.", p[0].Text);
        Assert.Equal("7", p[1].Page);
        Assert.Equal(PieceKind.Insight, p[2].Kind);
        Assert.Equal(1, p[2].AttachTo);
    }
}

public class RuleTests
{
    private static Card C(string id, params string[] books) => new(id, "claim", "c" + id, "b", "", "", "", books, "2026-01-01", "2026-01-01");

    [Fact]
    public void A_link_needs_a_reason_and_no_self_or_duplicate()
    {
        Assert.NotNull(Rules.Link("a", "b", Relation.Analogy, " ", []));
        Assert.NotNull(Rules.Link("a", "a", Relation.Analogy, "이유", []));
        var existing = new Link("l", "b", "a", Relation.Analogy, "r", "", "manual", "");
        Assert.NotNull(Rules.Link("a", "b", Relation.Analogy, "이유", [existing]));
        Assert.Null(Rules.Link("a", "b", Relation.Tension, "이유", [existing]));       // another relation is fine
    }

    [Fact]
    public void An_insight_needs_two_books_and_novelty()
    {
        Assert.NotNull(Rules.Insight("새 주장", "새것", [C("1", "A"), C("2", "A")]));
        Assert.NotNull(Rules.Insight("새 주장", "", [C("1", "A"), C("2", "B")]));
        Assert.NotNull(Rules.Insight("새 주장", "새것", [C("1", "A"), C("2")]));     // 미분류 does not count as a book
        Assert.Null(Rules.Insight("새 주장", "새것", [C("1", "A"), C("2", "B")]));
    }

    [Fact]
    public void Me_first_then_AI() { Assert.NotNull(Rules.OpenAi("  ")); Assert.Null(Rules.OpenAi("공통점")); }

    [Fact]
    public void AI_text_stays_AI_until_a_person_edits_it()
    {
        Assert.Equal(Author.Ai, Rules.AuthorAfterEdit(Author.Ai, false));
        Assert.Equal(Author.AiEdited, Rules.AuthorAfterEdit(Author.Ai, true));
        Assert.Equal(Author.Me, Rules.AuthorAfterEdit(Author.Me, true));
    }

    [Fact]
    public void Cards_grow_by_use()
    {
        var a = C("a", "A") with { Principle = "원리" };
        var b = C("b", "B"); var c = C("c", "C");
        var cards = new[] { a, b, c }.ToDictionary(x => x.Id);
        Assert.Equal(Growth.Seed, GrowthRules.Of(a, [], cards, false, false, false));
        var links = new[] { new Link("1", "a", "b", Relation.Analogy, "r", "", "m", ""), new Link("2", "c", "a", Relation.Support, "r", "", "m", "") };
        Assert.Equal(Growth.Sprout, GrowthRules.Of(a, links, cards, false, false, false));
        Assert.Equal(Growth.Tree, GrowthRules.Of(a, links, cards, true, false, false));
        Assert.Equal(Growth.Fruit, GrowthRules.Of(a, links, cards, false, true, false));
    }
}

public class FsrsTests
{
    [Fact]
    public void Good_answers_space_out_and_again_comes_back_soon()
    {
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var s = Fsrs.Review(Fsrs.New(t), Grade.Good, t);
        double first = (s.Due - t).TotalDays;
        var s2 = Fsrs.Review(s, Grade.Good, s.Due);
        Assert.True((s2.Due - s.Due).TotalDays > first);
        var s3 = Fsrs.Review(s2, Grade.Again, s2.Due);
        Assert.True((s3.Due - s2.Due).TotalDays <= 1);
        Assert.Equal(1, s3.Lapses);
        Assert.True(s3.Stability < s2.Stability);
    }

    [Fact]
    public void The_recall_prompt_never_repeats_the_body()
    {
        var c = new Card("1", "claim", "작은 불을 막을수록 큰불이 준비된다", "본문 비밀", "", "", "", [], "", "");
        Assert.DoesNotContain("본문 비밀", Fsrs.PromptFor(c));
    }
}

public class EngineTests
{
    private static Card C(string id, string book, string claim, string principle = "", string limits = "") =>
        new(id, "claim", claim, claim, principle, limits, "", [book], "2026-01-0" + (id.Length % 9 + 1), "");

    private static Library Lib(Card[] cards, Link[]? links = null, Suggestion[]? sugg = null, Book[]? books = null, Dictionary<(string, string), float[]>? vec = null) => new()
    {
        Books = (IReadOnlyList<Book>?)books ?? cards.SelectMany(c => c.BookIds).Distinct().Select(b => new Book(b, b, "", BookStatus.Reading, null, "", null, "")).ToList(),
        Cards = cards, Links = links ?? [], Suggestions = sugg ?? [], Now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        Vectors = vec ?? new Dictionary<(string, string), float[]>(),
    };

    [Fact]
    public void E2_unions_body_and_principle_neighbours_from_other_books_only()
    {
        var cards = new[]
        {
            C("a", "A", "작은 불을 막을수록 큰불이 준비된다", "작은 손실을 막으면 위험이 쌓인다"),
            C("b", "A", "작은 불을 막을수록 큰불이 온다", "같은 책"),
            C("c", "B", "구제금융은 더 큰 위기를 부른다", "작은 손실을 막으면 위험이 쌓인다"),
            C("d", "C", "작은 불을 막는 소방대", "전혀 다른 원리"),
        };
        var vec = cards.SelectMany(c => new[] { ((c.Id, Aspect.Body), FakeAi.Vector(c.Claim)), ((c.Id, Aspect.Principle), FakeAi.Vector(c.Principle)) }).ToDictionary(x => x.Item1, x => x.Item2);
        var lib = Lib(cards, vec: vec);
        var pairs = Engines.Analogies(lib, [cards[0]]);
        Assert.DoesNotContain(pairs, p => p.BId == "b");                  // same book
        Assert.Contains(pairs, p => p.BId == "c");                        // principle neighbour
        Assert.Contains(pairs, p => p.BId == "d");                        // body neighbour
        Assert.All(pairs, p => Assert.Equal(Engine.E2, p.Engine));
    }

    [Fact]
    public void Linked_or_already_suggested_pairs_are_not_suggested_again()
    {
        var cards = new[] { C("a", "A", "가나다라마"), C("b", "B", "가나다라바"), C("c", "C", "가나다라사") };
        var lib = Lib(cards, [new Link("l", "a", "b", Relation.Support, "r", "", "m", "")],
            [new Suggestion("s", "E1", "c", "a", 0, "2026-10-01T00:00:00.000Z", "", null, "reject", "unrelated", "2026-10-01T00:00:00.000Z")]);
        var pairs = Engines.Neighbours(lib, [cards[0]]);
        Assert.Empty(pairs);
    }

    [Fact]
    public void E3_matches_limits_to_the_other_claim()
    {
        var cards = new[] { C("a", "A", "규칙은 혁신을 막는다", limits: "안전이 중요한 분야에서는 규칙이 혁신을 돕는다"), C("b", "B", "안전이 중요한 분야에서는 규칙이 혁신을 돕는다"), C("c", "C", "고양이는 잠이 많다") };
        var vec = cards.SelectMany(c => new[] { ((c.Id, Aspect.Limits), FakeAi.Vector(c.Limits.Length > 0 ? c.Limits : "-")), ((c.Id, Aspect.Claim), FakeAi.Vector(c.Claim)) }).ToDictionary(x => x.Item1, x => x.Item2);
        var pairs = Engines.Tensions(Lib(cards, vec: vec), cards);
        Assert.Equal("b", pairs[0].BId);
    }

    [Fact]
    public void E4_finds_the_missing_side_and_discounts_hubs()
    {
        var cards = new[] { C("a", "A", "1"), C("b", "B", "2"), C("c", "C", "3") };
        var links = new[] { new Link("1", "a", "b", Relation.Analogy, "r", "", "m", ""), new Link("2", "b", "c", Relation.Apply, "r", "", "m", "") };
        var pairs = Engines.Bridges(Lib(cards, links));
        Assert.Single(pairs);
        Assert.Equal(("a", "c"), (pairs[0].AId, pairs[0].BId));
    }

    [Fact]
    public void Daily_three_never_repeat_a_card_or_a_book_pair_and_include_chance()
    {
        var rng = new Random(3);
        var cards = Enumerable.Range(0, 60).Select(i => C("c" + i.ToString("00"), "B" + (i % 6), "주장 " + i + " " + (i % 7))).ToArray();
        var lib = Lib(cards);
        var engines = new Dictionary<string, int>();
        for (int day = 0; day < 200; day++)
        {
            var pick = DailyPicker.Pick(lib, new Random(day));
            Assert.Equal(3, pick.Count);
            Assert.Equal(6, pick.SelectMany(p => new[] { p.AId, p.BId }).Distinct().Count());
            foreach (var p in pick) engines[p.Engine] = engines.GetValueOrDefault(p.Engine) + 1;
        }
        Assert.True(engines.GetValueOrDefault(Engine.E6) >= 600 * 0.15, "E6 floor");
    }

    [Fact]
    public void Ten_thousand_cards_compute_in_under_three_seconds()
    {
        var rng = new Random(1);
        var cards = Enumerable.Range(0, 10_000).Select(i => C("c" + i, "B" + (i % 300), "카드 주장 " + i, "원리 " + (i % 50), i % 3 == 0 ? "한계 " + i % 40 : "")).ToArray();
        var vec = new Dictionary<(string, string), float[]>();
        foreach (var c in cards)
            foreach (var a in new[] { Aspect.Body, Aspect.Principle, Aspect.Limits, Aspect.Claim })
            {
                var v = new float[1024];
                for (int i = 0; i < v.Length; i++) v[i] = (float)(rng.NextDouble() - 0.5);
                vec[(c.Id, a)] = KnowlBook.Ai.OllamaClient.Normalize(v);
            }
        var links = Enumerable.Range(0, 3000).Select(i => new Link("l" + i, "c" + rng.Next(10_000), "c" + rng.Next(10_000), Relation.Analogy, "r", "", "m", "")).Where(l => l.AId != l.BId).ToArray();
        var lib = Lib(cards, links, vec: vec);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var pick = DailyPicker.Pick(lib, new Random(1));
        sw.Stop();
        Assert.Equal(3, pick.Count);
        Assert.True(sw.Elapsed.TotalSeconds < 3, $"{sw.Elapsed.TotalSeconds:F2}s");
    }

    [Fact]
    public void Engines_work_without_any_vector()
    {
        var cards = new[] { C("a", "A", "작은 불을 막을수록 큰불이 준비된다"), C("b", "B", "작은 불을 끄면 큰불이 난다"), C("c", "C", "고양이") };
        var pick = DailyPicker.Pick(Lib(cards), new Random(1), 1);
        Assert.Single(pick);
    }
}

public class ContentLockTests
{
    [Fact]
    public void Only_the_hash_is_kept_and_it_verifies()
    {
        string h = ContentLock.Hash("비밀1234");
        Assert.DoesNotContain("비밀1234", h);
        Assert.True(ContentLock.Verify("비밀1234", h));
        Assert.False(ContentLock.Verify("비밀1235", h));
        Assert.False(ContentLock.Verify("비밀1234", "garbage"));
        Assert.NotNull(ContentLock.Validate("123"));
    }
}
