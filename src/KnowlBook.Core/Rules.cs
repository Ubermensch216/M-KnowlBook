namespace KnowlBook.Core;

/// <summary>The rules the app keeps whatever screen or source a write comes from (구현 계획 3절). Each returns null when allowed, else the reason for the user.</summary>
public static class Rules
{
    public static string? Link(string aId, string bId, string relation, string reason, IEnumerable<Link> existing)
    {
        if (aId == bId) return "카드를 자기 자신과 이을 수 없습니다.";
        if (!Relation.All.Contains(relation)) return "관계를 고르세요.";
        if (string.IsNullOrWhiteSpace(reason)) return "이유 없는 연결은 저장되지 않습니다. 왜 잇는지 한 문장을 쓰세요.";
        if (existing.Any(l => l.Relation == relation && ((l.AId == aId && l.BId == bId) || (l.AId == bId && l.BId == aId))))
            return "같은 관계의 연결이 이미 있습니다.";
        return null;
    }

    /// <summary>An insight needs material from at least two different books and something none of the material had.</summary>
    public static string? Insight(string claim, string novelty, IEnumerable<Card> material)
    {
        if (string.IsNullOrWhiteSpace(claim)) return "통찰을 한 문장으로 쓰세요.";
        if (string.IsNullOrWhiteSpace(novelty)) return "\"재료 카드 어느 것에도 없던 것\"을 쓸 수 없으면 통찰이 아니라 연결로 저장하세요.";
        int books = material.SelectMany(c => c.BookIds).Distinct().Count();
        if (books < 2) return "통찰 카드는 서로 다른 책 2권 이상에서 나온 카드로만 만들 수 있습니다.";
        return null;
    }

    /// <summary>내가 먼저, AI는 나중 (P2): the AI's view opens only after my own answer.</summary>
    public static string? OpenAi(string myAnswer) =>
        string.IsNullOrWhiteSpace(myAnswer) ? "먼저 내 생각을 쓰세요. AI의 의견은 그다음에 열립니다." : null;

    public static string? Card(string claim, string body, bool hasSource)
    {
        if (string.IsNullOrWhiteSpace(claim)) return "주장을 문장으로 쓰세요.";
        if (string.IsNullOrWhiteSpace(body)) return "발췌를 보지 않고 내 말로 다시 쓰세요.";
        if (!hasSource) return "근거(발췌나 생각)를 하나 이상 고르세요.";
        return null;
    }

    /// <summary>A sentence written by the AI keeps that author until a person changes it.</summary>
    public static string AuthorAfterEdit(string previousAuthor, bool textChanged) =>
        !textChanged ? previousAuthor : previousAuthor is Author.Ai or Author.AiEdited ? Author.AiEdited : Author.Me;
}

public enum Growth { Seed, Sprout, Tree, Fruit }

public static class GrowthRules
{
    public static string Label(Growth g) => g switch { Growth.Seed => "🌱 씨앗", Growth.Sprout => "🌿 새싹", Growth.Tree => "🌳 나무", _ => "🍎 열매" };

    /// <summary>Cards grow by use, not by tidying (기획서 3절 ②).</summary>
    public static Growth Of(Card card, IReadOnlyCollection<Link> links, IReadOnlyDictionary<string, Card> cards, bool recalled, bool inInsight, bool verified)
    {
        if (inInsight || verified) return Growth.Fruit;
        var mine = links.Where(l => l.AId == card.Id || l.BId == card.Id).ToList();
        int crossBook = mine.Count(l =>
        {
            string other = l.AId == card.Id ? l.BId : l.AId;
            return cards.TryGetValue(other, out var o) && o.BookIds.Any() && !o.BookIds.Intersect(card.BookIds).Any();
        });
        if (crossBook >= 2 && recalled) return Growth.Tree;
        if (card.Principle.Length > 0 && mine.Count >= 1) return Growth.Sprout;
        return Growth.Seed;
    }
}

public sealed record Graduation(bool ChangedMind, bool HasCard, bool HasCrossLink)
{
    public bool Complete => ChangedMind && HasCard && HasCrossLink;
    /// <summary>Finished, but no card of it is linked to another book's card.</summary>
    public bool Lonely => !HasCrossLink;
}

public static class GraduationRules
{
    public static Graduation Of(Book book, IReadOnlyCollection<Card> cards, IReadOnlyCollection<Link> links)
    {
        var byId = cards.ToDictionary(c => c.Id);
        var own = cards.Where(c => c.BookIds.Contains(book.Id)).Select(c => c.Id).ToHashSet();
        bool cross = links.Any(l =>
            (own.Contains(l.AId) && byId.TryGetValue(l.BId, out var b) && b.BookIds.Any(x => x != book.Id)) ||
            (own.Contains(l.BId) && byId.TryGetValue(l.AId, out var a) && a.BookIds.Any(x => x != book.Id)));
        return new Graduation(book.ChangedMind.Trim().Length > 0, own.Count > 0, cross);
    }

    /// <summary>Books that are finished but still stand alone; the engines call them back first.</summary>
    public static HashSet<string> LonelyBooks(IReadOnlyCollection<Book> books, IReadOnlyCollection<Card> cards, IReadOnlyCollection<Link> links) =>
        books.Where(b => b.Status == BookStatus.Done && Of(b, cards, links).Lonely).Select(b => b.Id).ToHashSet();
}
