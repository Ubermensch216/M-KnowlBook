namespace KnowlBook.Core;

public static class Aspect
{
    public const string Body = "body", Principle = "principle", Limits = "limits", Claim = "claim", Question = "question";
}

/// <summary>Everything the engines look at. Pure data, so the engines can be tested without a screen, a database or a model.</summary>
public sealed class Library
{
    public required IReadOnlyList<Book> Books { get; init; }
    public required IReadOnlyList<Card> Cards { get; init; }
    public required IReadOnlyList<Link> Links { get; init; }
    public required IReadOnlyList<Suggestion> Suggestions { get; init; }
    /// <summary>Unit-length vectors by (card id, aspect). Missing when no embedding model ran: the engines fall back to letters.</summary>
    public IReadOnlyDictionary<(string Id, string Aspect), float[]> Vectors { get; init; } = new Dictionary<(string, string), float[]>();
    public DateTime Now { get; init; } = DateTime.UtcNow;

    private Dictionary<string, Card>? _byId;
    public IReadOnlyDictionary<string, Card> ById => _byId ??= Cards.ToDictionary(c => c.Id);

    private HashSet<string>? _lonely;
    public HashSet<string> LonelyBooks => _lonely ??= GraduationRules.LonelyBooks(Books, Cards, Links);

    private HashSet<(string, string)>? _linked;
    public bool Linked(string a, string b) =>
        (_linked ??= Links.SelectMany(l => new[] { (l.AId, l.BId), (l.BId, l.AId) }).ToHashSet()).Contains((a, b));

    private HashSet<(string, string)>? _suggested;
    public bool SuggestedBefore(string a, string b) =>
        (_suggested ??= Suggestions.SelectMany(s => new[] { (s.AId, s.BId), (s.BId, s.AId) }).ToHashSet()).Contains((a, b));

    /// <summary>When each card was last put in front of the user (for "오래 안 본 카드 우선").</summary>
    public DateTime LastShown(string cardId) =>
        Suggestions.Where(s => s.AId == cardId || s.BId == cardId).Select(s => DateTime.TryParse(s.ShownAt, out var d) ? d : DateTime.MinValue)
                   .DefaultIfEmpty(DateTime.MinValue).Max();

    public static bool SameBook(Card a, Card b)
    {
        foreach (var x in a.BookIds)
            foreach (var y in b.BookIds)
                if (x == y) return true;
        return false;
    }

    public bool Lonely(Card c) => c.BookIds.Any(LonelyBooks.Contains);

    private readonly Dictionary<string, float[]?[]> _aligned = [];
    /// <summary>Vectors of one aspect in the order of <see cref="Cards"/> (null where missing): no dictionary lookup in the hot loop.</summary>
    public float[]?[] Aligned(string aspect)
    {
        if (!_aligned.TryGetValue(aspect, out var arr))
        {
            arr = new float[]?[Cards.Count];
            for (int i = 0; i < Cards.Count; i++) arr[i] = Vectors.TryGetValue((Cards[i].Id, aspect), out var v) ? v : null;
            _aligned[aspect] = arr;
        }
        return arr;
    }

    private readonly Dictionary<(string, string), HashSet<string>> _bigrams = [];
    public HashSet<string> BigramsOf(Card c, string aspect)
    {
        if (!_bigrams.TryGetValue((c.Id, aspect), out var set)) _bigrams[(c.Id, aspect)] = set = Text.Bigrams(Engines.TextOf(c, aspect));
        return set;
    }
}

/// <summary>
/// The pairing engines (기획서 5절, 구현 계획 4절). Each returns candidate pairs of cards from different books that are not yet linked and
/// were never suggested before. None of them asks the language model: E2 no longer filters with it (M0 G1a).
/// </summary>
public static class Engines
{
    public const int FocusLimit = 60;

    /// <summary>
    /// The cards the engines start from: cards of lonely books, cards not shown for the longest time, the newest cards. Bounded so that
    /// a library of 10,000 cards still computes in well under 3 seconds (each focus card is compared with every other card once per aspect).
    /// </summary>
    public static List<Card> Focus(Library lib, Random rng, int limit = FocusLimit)
    {
        var recentlyShown = lib.Suggestions.Where(s => DateTime.TryParse(s.ShownAt, out var d) && (lib.Now - d).TotalDays < 7)
                                .SelectMany(s => new[] { s.AId, s.BId }).ToHashSet();
        var pool = lib.Cards.Where(c => !recentlyShown.Contains(c.Id)).ToList();
        var lastShown = lib.Suggestions.SelectMany(s => new[] { (s.AId, s.ShownAt), (s.BId, s.ShownAt) })
                           .GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Max(x => x.Item2) ?? "");
        return pool.OrderByDescending(c => lib.Lonely(c))
                   .ThenBy(c => lastShown.GetValueOrDefault(c.Id, ""), StringComparer.Ordinal)      // never shown ("") first
                   .ThenByDescending(c => c.CreatedAt, StringComparer.Ordinal)
                   .ThenBy(_ => rng.Next())
                   .Take(limit).ToList();
    }

    private static bool Eligible(Library lib, Card a, Card b, HashSet<string> recentlyShown) =>
        a.Id != b.Id && !Library.SameBook(a, b) && (a.BookIds.Count > 0 || b.BookIds.Count > 0)
        && !lib.Linked(a.Id, b.Id) && !lib.SuggestedBefore(a.Id, b.Id) && !recentlyShown.Contains(b.Id);

    private static HashSet<string> RecentlyShown(Library lib) =>
        lib.Suggestions.Where(s => DateTime.TryParse(s.ShownAt, out var d) && (lib.Now - d).TotalDays < 7).SelectMany(s => new[] { s.AId, s.BId }).ToHashSet();

    /// <summary>Similarity of a's aspect to b's aspect; letters when either has no vector. Null when there is nothing to compare.</summary>
    public static double? Similarity(Library lib, Card a, string aspectA, Card b, string aspectB)
    {
        if (lib.Vectors.TryGetValue((a.Id, aspectA), out var va) && lib.Vectors.TryGetValue((b.Id, aspectB), out var vb)) return Text.Dot(va, vb);
        if (aspectA is Aspect.Principle or Aspect.Limits && TextOf(a, aspectA).Length == 0) return null;
        string ta = TextOf(a, aspectA), tb = TextOf(b, aspectB);
        if (ta.Length == 0 || tb.Length == 0) return null;
        if (aspectA == Aspect.Principle || aspectB == Aspect.Principle) return null;        // letters cannot see a shared principle
        return Text.Jaccard(lib.BigramsOf(a, aspectA), lib.BigramsOf(b, aspectB));
    }

    public static string TextOf(Card c, string aspect) => aspect switch
    {
        Aspect.Body => (c.Claim + "\n" + c.Body).Trim(),
        Aspect.Principle => c.PrincipleForIndex,
        Aspect.Limits => c.Limits,
        Aspect.Claim => c.Claim,
        _ => "",
    };

    /// <summary>
    /// The k most similar eligible cards for every focus card at once. The outer loop runs over the other cards so each vector is read from
    /// memory once (10,000 cards × 1024 numbers is 40 MB: reading it once per focus card made this memory-bound).
    /// </summary>
    private static List<(Card B, double S)>[] TopMany(Library lib, IReadOnlyList<Card> focus, string aspectA, string aspectB, int k, HashSet<string> recent)
    {
        var best = focus.Select(_ => new List<(Card B, double S)>(k + 1)).ToArray();
        void Offer(List<(Card B, double S)> list, Card b, double s)
        {
            int at = list.FindIndex(x => x.S < s);
            list.Insert(at < 0 ? list.Count : at, (b, s));
            if (list.Count > k) list.RemoveAt(k);
        }
        var va = focus.Select(a => lib.Vectors.TryGetValue((a.Id, aspectA), out var v) ? v : null).ToArray();
        var column = lib.Aligned(aspectB);
        for (int i = 0; i < column.Length; i++)
        {
            var b = lib.Cards[i];
            var vb = column[i];
            for (int f = 0; f < focus.Count; f++)
            {
                double s;
                if (va[f] is { } a)
                {
                    if (vb is null) continue;
                    s = Text.Dot(a, vb);
                }
                else if (Similarity(lib, focus[f], aspectA, b, aspectB) is { } v) s = v;
                else continue;
                var list = best[f];
                if (list.Count == k && s <= list[^1].S) continue;          // cheap test first, rules only for possible winners
                if (Eligible(lib, focus[f], b, recent)) Offer(list, b, s);
            }
        }
        return best;
    }

    /// <summary>E1 이웃: a card of another book on a similar subject.</summary>
    public static List<Pair> Neighbours(Library lib, IReadOnlyList<Card> focus)
    {
        var recent = RecentlyShown(lib);
        var result = new List<Pair>();
        var top = TopMany(lib, focus, Aspect.Body, Aspect.Body, 1, recent);
        for (int f = 0; f < focus.Count; f++)
            foreach (var (b, s) in top[f])
                result.Add(new Pair(focus[f].Id, b.Id, Engine.E1, s, "비슷한 주제"));
        return result.OrderByDescending(p => p.Score).ToList();
    }

    /// <summary>
    /// E2 유추 (구현 계획 4.1): body top 5 ∪ principle top 5 of other books' cards, ordered lonely book first, then the card not shown
    /// for the longest time. No filtering and no ranking by a model.
    /// </summary>
    public static List<Pair> Analogies(Library lib, IReadOnlyList<Card> focus, int k = 5)
    {
        var recent = RecentlyShown(lib);
        var result = new List<Pair>();
        var bodies = TopMany(lib, focus, Aspect.Body, Aspect.Body, k, recent);
        var withPrinciple = focus.Where(c => c.PrincipleForIndex.Length > 0).ToList();
        var principles = TopMany(lib, withPrinciple, Aspect.Principle, Aspect.Principle, k, recent);
        for (int f = 0; f < focus.Count; f++)
        {
            var a = focus[f];
            var body = bodies[f];
            int pi = withPrinciple.IndexOf(a);
            var principle = pi >= 0 ? principles[pi] : [];
            var union = body.Select(x => (x.B, x.S, Why: "본문이 닮음"))
                .Concat(principle.Select(x => (x.B, x.S, Why: "원리 문장이 닮음")))
                .GroupBy(x => x.B.Id).Select(g => g.OrderByDescending(x => x.S).First());
            result.AddRange(union.Select(x => new Pair(a.Id, x.B.Id, Engine.E2, x.S, x.Why)));
        }
        var lastShown = result.SelectMany(p => new[] { p.AId, p.BId }).Distinct().ToDictionary(id => id, lib.LastShown);
        return result.OrderByDescending(p => lib.Lonely(lib.ById[p.AId]) || lib.Lonely(lib.ById[p.BId]))
                     .ThenBy(p => lastShown[p.BId])
                     .ThenByDescending(p => p.Score).ToList();
    }

    /// <summary>E3 충돌 (구현 계획 4.5): A's limits ("when A is wrong") resemble B's claim. Passed M0 G2a; no model involved.</summary>
    public static List<Pair> Tensions(Library lib, IReadOnlyList<Card> focus, int k = 3)
    {
        var recent = RecentlyShown(lib);
        var result = new List<Pair>();
        var withLimits = focus.Where(c => c.Limits.Trim().Length > 0).ToList();
        var top = TopMany(lib, withLimits, Aspect.Limits, Aspect.Claim, k, recent);
        for (int f = 0; f < withLimits.Count; f++)
            foreach (var (b, s) in top[f])
                result.Add(new Pair(withLimits[f].Id, b.Id, Engine.E3, s, "한계 조건이 상대의 주장과 닮음"));
        return result.OrderByDescending(p => p.Score).ToList();
    }

    public static double Affinity(string relation) => relation switch
    {
        Relation.Analogy or Relation.Apply or Relation.Premise => 1.0,
        Relation.Support or Relation.Deepen => 0.7,
        Relation.Example => 0.5,
        _ => 0.6,
    };

    /// <summary>E4 다리 (구현 계획 4.2): A–B and B–C are linked by me, A–C is not; a B linked to everything counts less.</summary>
    public static List<Pair> Bridges(Library lib)
    {
        var recent = RecentlyShown(lib);
        var adj = new Dictionary<string, List<(string Other, string Rel)>>();
        foreach (var l in lib.Links)
        {
            (adj.TryGetValue(l.AId, out var x) ? x : adj[l.AId] = []).Add((l.BId, l.Relation));
            (adj.TryGetValue(l.BId, out var y) ? y : adj[l.BId] = []).Add((l.AId, l.Relation));
        }
        var score = new Dictionary<(string, string), double>();
        foreach (var (b, ns) in adj)
        {
            double weight = 1 / Math.Log2(1 + ns.Count);
            for (int i = 0; i < ns.Count; i++)
                for (int j = i + 1; j < ns.Count; j++)
                {
                    var (a, ra) = ns[i]; var (c, rc) = ns[j];
                    if (string.CompareOrdinal(a, c) > 0) (a, c) = (c, a);
                    if (!lib.ById.TryGetValue(a, out var ca) || !lib.ById.TryGetValue(c, out var cc)) continue;
                    if (!Eligible(lib, ca, cc, recent) || recent.Contains(a)) continue;
                    score[(a, c)] = score.GetValueOrDefault((a, c)) + weight * Affinity(ra) * Affinity(rc);
                }
        }
        return score.OrderByDescending(kv => kv.Value).Select(kv => new Pair(kv.Key.Item1, kv.Key.Item2, Engine.E4, kv.Value, "둘 다 같은 카드와 이어짐")).ToList();
    }

    /// <summary>E6 우연: random pairs of different books, the control group the other engines must beat (P7).</summary>
    public static List<Pair> Chance(Library lib, Random rng, int count = 10)
    {
        var recent = RecentlyShown(lib);
        var cards = lib.Cards.Where(c => c.BookIds.Count > 0 && !recent.Contains(c.Id)).ToList();
        var result = new List<Pair>();
        for (int tries = 0; tries < count * 30 && result.Count < count && cards.Count > 1; tries++)
        {
            var a = cards[rng.Next(cards.Count)]; var b = cards[rng.Next(cards.Count)];
            if (Eligible(lib, a, b, recent) && !result.Any(p => (p.AId == a.Id && p.BId == b.Id) || (p.AId == b.Id && p.BId == a.Id)))
                result.Add(new Pair(a.Id, b.Id, Engine.E6, 0, "무작위"));
        }
        return result;
    }
}

/// <summary>
/// Today's three games (구현 계획 4.3): every engine with the same weight for the first four weeks, then Thompson sampling on each engine's
/// acceptance; E6 always keeps at least 15%. No two games share a card or a pair of books, and the engine stays hidden until the decision.
/// </summary>
public static class DailyPicker
{
    public const int PerDay = 3;
    public const double ChanceFloor = 0.15;
    public const int EqualWeeks = 4;

    public static IReadOnlyList<Pair> Pick(Library lib, Random rng, int count = PerDay, bool includeTensions = true)
    {
        var focus = Engines.Focus(lib, rng);
        var byEngine = new Dictionary<string, Lazy<List<Pair>>>
        {
            [Engine.E1] = new(() => Engines.Neighbours(lib, focus)),
            [Engine.E2] = new(() => Engines.Analogies(lib, focus)),
            [Engine.E4] = new(() => Engines.Bridges(lib)),
            [Engine.E6] = new(() => Engines.Chance(lib, rng)),
        };
        if (includeTensions) byEngine[Engine.E3] = new(() => Engines.Tensions(lib, focus));

        var chosen = new List<Pair>();
        var usedCards = new HashSet<string>();
        var usedBookPairs = new HashSet<string>();
        var usedEngines = new HashSet<string>();
        bool equal = EqualPhase(lib);
        for (int slot = 0; slot < count; slot++)
        {
            var available = byEngine.Where(kv => kv.Value.Value.Any(p => Fits(lib, p, usedCards, usedBookPairs))).Select(kv => kv.Key).ToList();
            if (available.Count == 0) break;
            string engine;
            if (available.Contains(Engine.E6) && rng.NextDouble() < ChanceFloor) engine = Engine.E6;
            else
            {
                var fresh = available.Where(e => !usedEngines.Contains(e)).ToList();       // engine diversity first
                var pool = fresh.Count > 0 ? fresh : available;
                engine = equal ? pool[rng.Next(pool.Count)] : pool.OrderByDescending(e => Sample(lib, e, rng)).First();
            }
            var pair = byEngine[engine].Value.First(p => Fits(lib, p, usedCards, usedBookPairs));
            chosen.Add(pair);
            usedEngines.Add(engine);
            usedCards.Add(pair.AId); usedCards.Add(pair.BId);
            usedBookPairs.Add(BookPair(lib, pair));
        }
        return chosen;
    }

    private static string BookPair(Library lib, Pair p)
    {
        string a = string.Join(",", lib.ById[p.AId].BookIds.Order()), b = string.Join(",", lib.ById[p.BId].BookIds.Order());
        return string.CompareOrdinal(a, b) < 0 ? a + "|" + b : b + "|" + a;
    }

    private static bool Fits(Library lib, Pair p, HashSet<string> cards, HashSet<string> bookPairs) =>
        !cards.Contains(p.AId) && !cards.Contains(p.BId) && !bookPairs.Contains(BookPair(lib, p));

    public static bool EqualPhase(Library lib)
    {
        var first = lib.Suggestions.Select(s => DateTime.TryParse(s.ShownAt, out var d) ? d : (DateTime?)null).Where(d => d.HasValue).Min();
        return first is null || (lib.Now - first.Value).TotalDays < EqualWeeks * 7;
    }

    public static (int Adopted, int Decided) Record(Library lib, string engine)
    {
        var decided = lib.Suggestions.Where(s => s.Engine == engine && s.Decided && s.Outcome != "later").ToList();
        return (decided.Count(s => s.Adopted), decided.Count);
    }

    private static double Sample(Library lib, string engine, Random rng)
    {
        var (adopted, decided) = Record(lib, engine);
        return Beta(rng, 1 + adopted, 1 + decided - adopted);
    }

    public static double Beta(Random rng, double a, double b)
    {
        double x = Gamma(rng, a), y = Gamma(rng, b);
        return x / (x + y);
    }

    /// <summary>Marsaglia–Tsang.</summary>
    private static double Gamma(Random rng, double shape)
    {
        if (shape < 1) return Gamma(rng, shape + 1) * Math.Pow(rng.NextDouble(), 1 / shape);
        double d = shape - 1.0 / 3, c = 1 / Math.Sqrt(9 * d);
        while (true)
        {
            double x, v;
            do
            {
                double u1 = 1 - rng.NextDouble(), u2 = rng.NextDouble();
                x = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                v = 1 + c * x;
            } while (v <= 0);
            v = v * v * v;
            double u = rng.NextDouble();
            if (u < 1 - 0.0331 * x * x * x * x || Math.Log(u) < 0.5 * x * x + d * (1 - v + Math.Log(v))) return d * v;
        }
    }
}

/// <summary>E5 화두: which cards might answer one of my big questions.</summary>
public static class QuestionEngine
{
    public const int MaxActive = 12;
    public const double VectorThreshold = 0.55, LetterThreshold = 0.12;

    public static List<(string CardId, double Score)> Hits(string question, float[]? questionVector, Library lib, int k = 5)
    {
        var qb = Text.Bigrams(question);
        return lib.Cards.Select(c =>
        {
            if (questionVector is not null && lib.Vectors.TryGetValue((c.Id, Aspect.Body), out var v)) return (c.Id, S: (double)Text.Dot(questionVector, v), Vec: true);
            return (c.Id, S: Text.Jaccard(qb, Text.Bigrams(Engines.TextOf(c, Aspect.Body))), Vec: false);
        }).Where(x => x.S >= (x.Vec ? VectorThreshold : LetterThreshold))
          .OrderByDescending(x => x.S).Take(k).Select(x => (x.Id, x.S)).ToList();
    }
}
