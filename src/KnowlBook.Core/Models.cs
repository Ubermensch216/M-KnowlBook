namespace KnowlBook.Core;

/// <summary>Identifiers are UUIDv7 text: they sort by creation time and never collide between devices (D10).</summary>
public static class Ids
{
    public static string New() => Guid.CreateVersion7().ToString("N");
}

public static class BookStatus
{
    public const string Want = "want", Reading = "reading", Done = "done", Dropped = "dropped";
    public static readonly string[] All = [Want, Reading, Done, Dropped];
    public static string Label(string s) => s switch { Want => "읽고 싶은", Reading => "읽는 중", Done => "다 읽은", Dropped => "그만 읽은", _ => s };
}

/// <summary>The first character of a line in the entry screen decides what the line is (기획서 3절 ①).</summary>
public static class PieceKind
{
    public const string Excerpt = "excerpt", Insight = "insight", Question = "question", Objection = "objection", Association = "association", Application = "application";
    public static readonly string[] Thoughts = [Insight, Question, Objection, Association, Application];
    public static string Label(string k) => k switch
    {
        Excerpt => "발췌", Insight => "깨달음", Question => "질문", Objection => "반론", Association => "떠오른 것", Application => "적용", _ => k,
    };
}

public static class Relation
{
    public const string Support = "support", Tension = "tension", Deepen = "deepen", Example = "example", Analogy = "analogy", Premise = "premise", Apply = "apply";
    public static readonly string[] All = [Support, Tension, Deepen, Example, Analogy, Premise, Apply];
    public static string Label(string r) => r switch
    {
        Support => "지지", Tension => "반박·긴장", Deepen => "심화", Example => "사례", Analogy => "유추", Premise => "전제", Apply => "적용", _ => r,
    };
    public static string Question(string r) => r switch
    {
        Support => "이것이 저것을 뒷받침하는가", Tension => "둘이 동시에 참일 수 있는가", Deepen => "같은 주장을 더 깊이 파는가",
        Example => "저 원리의 구체적 장면인가", Analogy => "소재는 다르지만 원리가 같은가", Premise => "이것 없이 저것이 성립하는가",
        Apply => "이 생각을 저 영역에 쓸 수 있는가", _ => "",
    };
}

public static class Author
{
    public const string Me = "me", Ai = "ai", AiEdited = "ai_edited", Book = "book";
    public static string Label(string a) => a switch { Me => "나", Ai => "AI 제안", AiEdited => "AI 제안을 내가 고침", Book => "저자", _ => a };
}

public static class Engine
{
    public const string E1 = "E1", E2 = "E2", E3 = "E3", E4 = "E4", E5 = "E5", E6 = "E6";
    public static readonly string[] Pairing = [E1, E2, E3, E4, E6];
    public static string Label(string e) => e switch
    {
        E1 => "이웃", E2 => "유추", E3 => "충돌", E4 => "다리", E5 => "화두", E6 => "우연", "manual" => "직접", _ => e,
    };
}

public static class InsightKind
{
    public static readonly string[] All = ["claim", "question", "solution", "prediction", "rule"];
    public static string Label(string k) => k switch
    {
        "claim" => "새 주장", "question" => "새 질문", "solution" => "문제 해법", "prediction" => "예측", "rule" => "실천 규칙", _ => k,
    };
}

public static class RejectReason
{
    public static readonly string[] All = ["unrelated", "obvious", "forced", "later"];
    public static string Label(string r) => r switch { "unrelated" => "무관", "obvious" => "뻔함", "forced" => "억지", "later" => "나중에", _ => r };
}

public sealed record Book(string Id, string Title, string Authors, string Status, string? FinishedOn, string ChangedMind, string? GraduatedAt, string CreatedAt)
{
    public string Isbn13 { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string Translators { get; init; } = "";
    public string PubDate { get; init; } = "";
    public string Description { get; init; } = "";
    /// <summary>Relative to the data folder ("covers/ID.jpg"); empty when there is no picture.</summary>
    public string CoverPath { get; init; } = "";
    public string StartedOn { get; init; } = "";
}

public sealed record Excerpt(string Id, string? BookId, string Text, string Page, string Source, string CreatedAt);

public sealed record Thought(string Id, string? BookId, string? ExcerptId, string Kind, string Text, string CreatedAt);

/// <param name="BookIds">The books this card comes from (through its sources). Empty = 미분류.</param>
public sealed record Card(string Id, string Kind, string Claim, string Body, string Principle, string Limits, string RelationToMe,
                          IReadOnlyList<string> BookIds, string CreatedAt, string UpdatedAt)
{
    public string PrincipleDraft { get; init; } = "";
    /// <summary>The user's own principle sentence first, else the AI draft (구현 계획 4.1).</summary>
    public string PrincipleForIndex => Principle.Length > 0 ? Principle : PrincipleDraft;
}

public sealed record Link(string Id, string AId, string BId, string Relation, string Reason, string BreaksAt, string Origin, string CreatedAt);

public sealed record Insight(string Id, string Kind, string Claim, string Body, string Novelty, IReadOnlyList<string> CardIds, string Author, string CreatedAt);

public sealed record Suggestion(string Id, string Engine, string AId, string BId, double Score, string ShownAt, string MyAnswer,
                                string? AiOpenedAt, string Outcome, string RejectReason, string? DecidedAt)
{
    public bool Decided => DecidedAt is not null;
    public bool Adopted => Outcome is "link" or "insight";
}

public sealed record Pair(string AId, string BId, string Engine, double Score, string Why);
