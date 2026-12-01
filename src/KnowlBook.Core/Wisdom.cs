namespace KnowlBook.Core;

public sealed record Practice(string Id, string EntityId, string IfText, string ThenText, string CheckOn, string Status);
public sealed record Reflection(string Id, string PracticeId, string Result, string WhatChanged, string CreatedAt);
public sealed record Revision(string Id, string Entity, string EntityId, string Field, string Old, string New, string Reason, string CreatedAt);
public sealed record RecallLog(string ItemId, string EntityId, int Grade, string ReviewedAt);
public sealed record ChapterItem(string EntityKind, string EntityId, int Position);
public sealed record Chapter(string Id, string Title, int Position, string Outline, string Body, bool Locked, IReadOnlyList<ChapterItem> Items);
public sealed record ExcerptRef(string Id, string? BookId, string Page);

/// <summary>기획서 10절. Every number is recomputed from the raw tables; nothing is stored.</summary>
public sealed record Metrics(
    int LivingInsights, double CrossBookLinkRate, double LonelyBookRate, double DigestRate, double? EngineAdvantage,
    double MyInsightRate, int WisdomLoopsThisMonth, double? GameWeeksRate,
    IReadOnlyDictionary<string, (int Adopted, int Decided)> Engines);

public static class MetricsCalc
{
    public static Metrics Compute(Library lib, IReadOnlyList<Insight> insights, IReadOnlyList<ExcerptRef> excerpts,
        IReadOnlyCollection<string> excerptIdsUsedAsSources, IReadOnlyList<Revision> revisions,
        IReadOnlyDictionary<string, DateTime> insightLastUsed, DateTime now)
    {
        var cards = lib.Cards;
        int crossLinked = cards.Count(c => lib.Links.Any(l =>
        {
            if (l.AId != c.Id && l.BId != c.Id) return false;
            string o = l.AId == c.Id ? l.BId : l.AId;
            return lib.ById.TryGetValue(o, out var oc) && oc.BookIds.Any() && !Library.SameBook(c, oc);
        }));
        var done = lib.Books.Where(b => b.Status == BookStatus.Done).ToList();
        int lonely = done.Count(b => lib.LonelyBooks.Contains(b.Id));

        var engines = Core.Engine.Pairing.ToDictionary(e => e, e => DailyPicker.Record(lib, e));
        double Rate((int A, int D) x) => x.D == 0 ? double.NaN : (double)x.A / x.D;
        var e6 = Rate(engines[Core.Engine.E6]);
        var others = engines.Where(kv => kv.Key != Core.Engine.E6).Select(kv => kv.Value).Aggregate((0, 0), (s, x) => (s.Item1 + x.Adopted, s.Item2 + x.Decided));
        double? advantage = double.IsNaN(e6) || e6 == 0 || others.Item2 == 0 ? null : Rate(others) / e6;

        // 살아 있는 통찰: from 2+ books, written by me, used again within 30 days (link, practice, chapter, recall)
        int living = insights.Count(i =>
            i.Author == Author.Me && i.CardIds.Where(lib.ById.ContainsKey).SelectMany(id => lib.ById[id].BookIds).Distinct().Count() >= 2
            && insightLastUsed.TryGetValue(i.Id, out var used) && (now - used).TotalDays <= 30);

        int loops = revisions.Count(r => r.Entity == "cards" && r.Field == "limits" && r.Reason.StartsWith("회고", StringComparison.Ordinal)
                                         && DateTime.TryParse(r.CreatedAt, out var d) && d.Year == now.Year && d.Month == now.Month);

        // 대국 지속: weeks with games on 4+ days, among weeks since the first game
        var days = lib.Suggestions.Where(s => s.Decided && DateTime.TryParse(s.DecidedAt, out _)).Select(s => DateTime.Parse(s.DecidedAt!).Date).Distinct().ToList();
        double? weeks = null;
        if (days.Count > 0)
        {
            var byWeek = days.GroupBy(d => d.AddDays(-(((int)d.DayOfWeek + 6) % 7))).ToDictionary(g => g.Key, g => g.Count());
            var first = byWeek.Keys.Min();
            int total = (int)((now.Date - first).TotalDays / 7) + 1;
            weeks = (double)byWeek.Count(kv => kv.Value >= 4) / total;
        }
        return new Metrics(living,
            cards.Count == 0 ? 0 : (double)crossLinked / cards.Count,
            done.Count == 0 ? 0 : (double)lonely / done.Count,
            excerpts.Count == 0 ? 0 : (double)excerpts.Count(e => excerptIdsUsedAsSources.Contains(e.Id)) / excerpts.Count,
            advantage,
            insights.Count == 0 ? 0 : (double)insights.Count(i => i.Author == Author.Me) / insights.Count,
            loops, weeks, engines);
    }
}

/// <summary>The rule-based editor of "나의 책" (기획서 7절): it points at problems, it does not write.</summary>
public static class Editor
{
    public static List<string> Review(Chapter chapter, Library lib, IReadOnlyList<Insight> insights)
    {
        var notes = new List<string>();
        var cardIds = chapter.Items.Where(i => i.EntityKind == "card").Select(i => i.EntityId)
            .Concat(chapter.Items.Where(i => i.EntityKind == "insight").SelectMany(i => insights.FirstOrDefault(x => x.Id == i.EntityId)?.CardIds ?? []))
            .Distinct().Where(lib.ById.ContainsKey).ToList();

        var paragraphs = chapter.Body.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                                .Where(p => !p.StartsWith('#')).ToList();
        int unsupported = paragraphs.Count(p => !Citations.Refs(p).Any());
        if (unsupported > 0) notes.Add($"근거(카드·통찰 인용) 없는 문단이 {unsupported}개 있습니다.");

        if (cardIds.Count > 0)
        {
            bool tension = lib.Links.Any(l => l.Relation == Relation.Tension && (cardIds.Contains(l.AId) || cardIds.Contains(l.BId)));
            bool objection = paragraphs.Any(p => p.Contains("반론") || p.Contains("반대로") || p.Contains("그러나"));
            if (!tension && !objection) notes.Add("반론이 하나도 없는 장입니다. 반박·긴장 연결이나 반대 의견을 다뤄 보세요.");

            var books = cardIds.SelectMany(id => lib.ById[id].BookIds).ToList();
            if (books.Count >= 3)
            {
                var top = books.GroupBy(b => b).OrderByDescending(g => g.Count()).First();
                if (top.Count() >= 0.6 * books.Count)
                {
                    var title = lib.Books.FirstOrDefault(b => b.Id == top.Key)?.Title ?? "한 책";
                    notes.Add($"재료의 {top.Count() * 100 / books.Count}%가 『{title}』에서 나왔습니다. 한 책에 쏠린 장입니다.");
                }
            }
            var noLimits = cardIds.Select(id => lib.ById[id]).Where(c => c.Kind == "claim" && c.Limits.Trim().Length == 0).ToList();
            if (noLimits.Count > 0) notes.Add($"한계 조건이 빠진 주장 {noLimits.Count}개: " + string.Join(", ", noLimits.Take(3).Select(c => "\"" + Text.Short(c.Claim, 20) + "\"")));
        }
        else notes.Add("이 장에 배치한 카드나 통찰이 없습니다.");
        return notes;
    }

    /// <summary>"이 장을 쓸 때가 되었습니다": insights that gather (share cards or link to each other's cards) from 3+ books, 3+ insights.</summary>
    public static List<List<Insight>> ChapterCandidates(IReadOnlyList<Insight> insights, Library lib, IReadOnlyCollection<string> alreadyPlaced,
        IReadOnlyDictionary<(string, string), double>? similarity = null)
    {
        var pool = insights.Where(i => !alreadyPlaced.Contains(i.Id)).ToList();
        var parent = pool.ToDictionary(i => i.Id, i => i.Id);
        string Find(string x) => parent[x] == x ? x : parent[x] = Find(parent[x]);
        for (int i = 0; i < pool.Count; i++)
            for (int j = i + 1; j < pool.Count; j++)
            {
                var a = pool[i]; var b = pool[j];
                bool shared = a.CardIds.Intersect(b.CardIds).Any()
                    || lib.Links.Any(l => (a.CardIds.Contains(l.AId) && b.CardIds.Contains(l.BId)) || (a.CardIds.Contains(l.BId) && b.CardIds.Contains(l.AId)))
                    || (similarity?.TryGetValue((a.Id, b.Id), out var s) == true && s >= 0.6);
                if (shared) parent[Find(a.Id)] = Find(b.Id);
            }
        return pool.GroupBy(i => Find(i.Id)).Select(g => g.ToList())
            .Where(g => g.Count >= 3 && g.SelectMany(i => i.CardIds).Where(lib.ById.ContainsKey).SelectMany(id => lib.ById[id].BookIds).Distinct().Count() >= 3)
            .OrderByDescending(g => g.Count).ToList();
    }
}

/// <summary>References inside a chapter's text: [[card:ID]] or [[insight:ID]]. Exported as footnotes with book and page.</summary>
public static partial class Citations
{
    [System.Text.RegularExpressions.GeneratedRegex(@"\[\[(card|insight):([0-9a-f]{32})\]\]")]
    private static partial System.Text.RegularExpressions.Regex Pattern();

    public static IEnumerable<(string Kind, string Id, int Index, int Length)> Refs(string text) =>
        Pattern().Matches(text).Select(m => (m.Groups[1].Value, m.Groups[2].Value, m.Index, m.Length));

    public static string Tag(string kind, string id) => $"[[{kind}:{id}]]";
}

/// <summary>주간호: the week's cards, links, insights and open tensions on one page. The app counts and lists; writing is optional.</summary>
public static class WeeklyIssue
{
    public static DateTime WeekStart(DateTime day) => day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static string Build(DateTime weekStart, Library lib, IReadOnlyList<Insight> insights, string note = "")
    {
        DateTime end = weekStart.AddDays(7);
        bool In(string at) => DateTime.TryParse(at, out var d) && d >= weekStart && d < end;
        var cards = lib.Cards.Where(c => In(c.CreatedAt)).ToList();
        var links = lib.Links.Where(l => In(l.CreatedAt)).ToList();
        var newInsights = insights.Where(i => In(i.CreatedAt)).ToList();
        var openTensions = lib.Links.Where(l => l.Relation == Relation.Tension && l.BreaksAt.Trim().Length == 0).ToList();
        string Claim(string id) => lib.ById.TryGetValue(id, out var c) ? Text.Short(c.Claim, 50) : "(삭제된 카드)";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# 주간호 {weekStart:yyyy-MM-dd} 주");
        sb.AppendLine();
        sb.AppendLine($"새 카드 {cards.Count} · 새 연결 {links.Count} · 새 통찰 {newInsights.Count} · 풀리지 않은 긴장 {openTensions.Count}");
        void Section(string title, IEnumerable<string> lines)
        {
            var list = lines.ToList();
            if (list.Count == 0) return;
            sb.AppendLine().AppendLine($"## {title}");
            foreach (var l in list) sb.AppendLine("- " + l);
        }
        Section("통찰", newInsights.Select(i => i.Claim + (i.Novelty.Length > 0 ? $" — 새로운 것: {i.Novelty}" : "")));
        Section("연결", links.Select(l => $"{Claim(l.AId)} ↔ {Claim(l.BId)} ({Relation.Label(l.Relation)}): {l.Reason}"));
        Section("카드", cards.Select(c => c.Claim));
        Section("풀리지 않은 긴장", openTensions.Take(10).Select(l => $"{Claim(l.AId)} ↔ {Claim(l.BId)}: {l.Reason}"));
        if (note.Trim().Length > 0) sb.AppendLine().AppendLine("## 이번 주의 생각").AppendLine(note.Trim());
        return sb.ToString();
    }
}
