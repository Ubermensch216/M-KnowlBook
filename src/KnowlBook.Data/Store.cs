using System.Globalization;
using KnowlBook.Core;

namespace KnowlBook.Data;

/// <summary>What the screens ask for. Keeps the rules of <see cref="Rules"/> on every write, whatever screen it comes from.</summary>
public sealed class Store(Db db)
{
    public Db Db { get; } = db;
    private string Now => Db.NowText;

    private static string S(object? v) => v as string ?? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";
    private static string? N(object? v) => v is null ? null : S(v);
    private static double D(object? v) => v switch { null => 0, long l => l, double d => d, _ => double.TryParse(S(v), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0 };
    private static int I(object? v) => (int)D(v);

    // ───────────────────────── books

    public string AddBook(string title, string authors = "", string status = BookStatus.Reading, string isbn13 = "", string publisher = "",
        string translators = "", string pubDate = "", string description = "", string coverUrl = "")
    {
        if (string.IsNullOrWhiteSpace(title)) throw new RuleException("책 제목을 쓰세요.");
        if (!BookStatus.All.Contains(status)) throw new RuleException("책 상태가 올바르지 않습니다.");
        string id = Ids.New();
        Db.Upsert("books", id, ("title", title.Trim()), ("authors", authors.Trim()), ("status", status), ("isbn13", isbn13.Trim()),
            ("publisher", publisher.Trim()), ("translators", translators.Trim()), ("pub_date", pubDate.Trim()), ("description", description.Trim()),
            ("cover_url", coverUrl.Trim()), ("cover_path", ""), ("started_on", status == BookStatus.Reading ? Now[..10] : null),
            ("finished_on", status == BookStatus.Done ? Now[..10] : null), ("changed_mind", ""), ("created_at", Now), ("updated_at", Now));
        return id;
    }

    /// <summary>A book with the same ISBN already on the shelves (deleted ones excluded).</summary>
    public Book? BookByIsbn(string isbn13) => isbn13.Trim().Length == 0 ? null
        : Db.Rows("SELECT * FROM books WHERE isbn13=$0 AND deleted_at IS NULL", isbn13.Trim()).Select(ToBook).FirstOrDefault();

    public void DeleteBook(string id) => Db.SoftDelete("books", id);

    public void UpdateBook(string id, params (string Field, object? Value)[] fields)
    {
        var f = fields.ToDictionary(x => x.Field, x => x.Value);
        if (f.TryGetValue("status", out var st) && Equals(st, BookStatus.Done) && Book(id)?.FinishedOn is null) f["finished_on"] = Now[..10];
        if (f.TryGetValue("status", out st) && Equals(st, BookStatus.Reading) && string.IsNullOrEmpty(Book(id)?.StartedOn)) f["started_on"] = Now[..10];
        f["updated_at"] = Now;
        Db.Upsert("books", id, f);
    }

    private static Book ToBook(Dictionary<string, object?> r) =>
        new(S(r["id"]), S(r["title"]), S(r["authors"]), S(r["status"]), N(r["finished_on"]), S(r["changed_mind"]), N(r["graduated_at"]), S(r["created_at"]))
        {
            Isbn13 = S(r["isbn13"]), Publisher = S(r["publisher"]), Translators = S(r["translators"]), PubDate = S(r["pub_date"]),
            Description = S(r["description"]), CoverPath = S(r["cover_path"]), StartedOn = S(r["started_on"]),
        };

    public List<Book> Books() => Db.Rows("SELECT * FROM books WHERE deleted_at IS NULL ORDER BY created_at DESC").Select(ToBook).ToList();
    public Book? Book(string id) => Db.Rows("SELECT * FROM books WHERE id=$0", id).Select(ToBook).FirstOrDefault();

    /// <summary>졸업식: the sentence this book changed in me. Graduation is recorded when the three conditions hold, never forced.</summary>
    public Graduation Graduate(string bookId, string changedMind)
    {
        UpdateBook(bookId, ("changed_mind", changedMind.Trim()));
        var lib = Library();
        var g = GraduationRules.Of(lib.Books.First(b => b.Id == bookId), lib.Cards, lib.Links);
        if (g.Complete && Book(bookId)!.GraduatedAt is null) UpdateBook(bookId, ("graduated_at", Now));
        return g;
    }

    // ───────────────────────── capture

    public string AddExcerpt(string? bookId, string text, string page = "", string source = "typed")
    {
        string id = Ids.New();
        Db.Upsert("excerpts", id, ("book_id", bookId), ("text", text.Trim()), ("page", page), ("source", source), ("created_at", Now), ("updated_at", Now));
        return id;
    }

    public string AddThought(string? bookId, string? excerptId, string kind, string text, string page = "")
    {
        if (!PieceKind.Thoughts.Contains(kind)) throw new RuleException("생각의 종류가 올바르지 않습니다.");
        string id = Ids.New();
        Db.Upsert("thoughts", id, ("book_id", bookId), ("excerpt_id", excerptId), ("kind", kind), ("text", text.Trim()), ("page", page), ("created_at", Now), ("updated_at", Now));
        return id;
    }

    /// <summary>Saves the pieces of the entry screen in one transaction; thoughts hang on the excerpt above them.</summary>
    public List<string> SavePieces(string? bookId, IReadOnlyList<Piece> pieces, string source = "typed") => Db.Tx(() =>
    {
        var ids = new List<string>();
        var excerptIds = new Dictionary<int, string>();
        for (int i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            if (p.Kind == PieceKind.Excerpt) ids.Add(excerptIds[i] = AddExcerpt(bookId, p.Text, p.Page, source));
            else ids.Add(AddThought(bookId, p.AttachTo is int a && excerptIds.TryGetValue(a, out var e) ? e : null, p.Kind, p.Text, p.Page));
        }
        return ids;
    });

    /// <summary>기억으로 등록: a book read long ago, three thoughts that are still there.</summary>
    public List<string> RegisterFromMemory(string bookId, IEnumerable<string> thoughts) => Db.Tx(() =>
        thoughts.Where(t => t.Trim().Length > 0).Select(t => AddThought(bookId, null, PieceKind.Insight, t)).ToList());

    public sealed record InboxItem(string Id, string Table, string? BookId, string Kind, string Text, string Page, string CreatedAt, string? ExcerptId);

    public List<InboxItem> Pieces(string? bookId = null, bool inboxOnly = false, bool includeArchived = false)
    {
        string used = inboxOnly ? " AND id NOT IN (SELECT excerpt_id FROM card_sources WHERE deleted_at IS NULL AND excerpt_id IS NOT NULL)" : "";
        string usedT = inboxOnly ? " AND id NOT IN (SELECT thought_id FROM card_sources WHERE deleted_at IS NULL AND thought_id IS NOT NULL)" : "";
        string arch = includeArchived ? "" : " AND archived_at IS NULL";
        string book = bookId is null ? "" : " AND book_id=$0";
        var ex = Db.Rows($"SELECT * FROM excerpts WHERE deleted_at IS NULL{arch}{book}{used}", bookId)
            .Select(r => new InboxItem(S(r["id"]), "excerpts", N(r["book_id"]), PieceKind.Excerpt, S(r["text"]), S(r["page"]), S(r["created_at"]), null));
        var th = Db.Rows($"SELECT * FROM thoughts WHERE deleted_at IS NULL{arch}{book}{usedT}", bookId)
            .Select(r => new InboxItem(S(r["id"]), "thoughts", N(r["book_id"]), S(r["kind"]), S(r["text"]), S(r["page"]), S(r["created_at"]), N(r["excerpt_id"])));
        return ex.Concat(th).OrderBy(x => x.CreatedAt, StringComparer.Ordinal).ToList();
    }

    /// <summary>담기함 items older than 30 days are put away quietly, so they never pile up as homework.</summary>
    public int ArchiveOldInbox(int days = 30)
    {
        string cutoff = Db.Now(Db.Clock().AddDays(-days));
        var old = Pieces(inboxOnly: true).Where(p => string.CompareOrdinal(p.CreatedAt, cutoff) < 0).ToList();
        Db.Tx(() => { foreach (var p in old) Db.Upsert(p.Table, p.Id, ("archived_at", Now)); });
        return old.Count;
    }

    public (string Text, string Page)? Draft(string bookId) =>
        Db.Rows("SELECT text,page FROM drafts WHERE book_id=$0", bookId).Select(r => (S(r["text"]), S(r["page"]))).Cast<(string, string)?>().FirstOrDefault();

    /// <summary>The entry screen's unsaved text, saved as it is typed (device-local, not in the change log).</summary>
    public void SaveDraft(string bookId, string text, string page) =>
        Db.Exec("INSERT INTO drafts(book_id,text,page,updated_at) VALUES($0,$1,$2,$3) ON CONFLICT(book_id) DO UPDATE SET text=excluded.text,page=excluded.page,updated_at=excluded.updated_at",
            bookId, text, page, Now);

    // ───────────────────────── cards

    public sealed record CardInput(string Kind, string Claim, string Body, string Principle, string Limits, string RelationToMe);
    public sealed record SourceRef(string? ExcerptId, string? ThoughtId);

    public string CreateCard(CardInput c, IReadOnlyList<SourceRef> sources, string? bookIdWhenNoSource = null)
    {
        if (Rules.Card(c.Claim, c.Body, sources.Count > 0 || bookIdWhenNoSource is not null) is { } err) throw new RuleException(err);
        return Db.Tx(() =>
        {
            string id = Ids.New();
            Db.Upsert("cards", id, ("kind", c.Kind), ("claim", c.Claim.Trim()), ("body", c.Body.Trim()), ("principle", c.Principle.Trim()),
                ("principle_draft", ""), ("limits", c.Limits.Trim()), ("relation_to_me", c.RelationToMe.Trim()), ("created_at", Now), ("updated_at", Now));
            foreach (var f in new[] { "claim", "body", "principle", "limits", "relation_to_me" })
                if (Field(c, f).Trim().Length > 0) SetAuthor("cards", id, f, Core.Author.Me);
            foreach (var s in sources) AddSource(id, s);
            if (sources.Count == 0 && bookIdWhenNoSource is not null)
                Db.Upsert("card_sources", Ids.New(), ("card_id", id), ("book_id", bookIdWhenNoSource), ("created_at", Now));
            EnsureRecall("cards", id);
            return id;
        });
    }

    private static string Field(CardInput c, string f) => f switch
    {
        "claim" => c.Claim, "body" => c.Body, "principle" => c.Principle, "limits" => c.Limits, _ => c.RelationToMe,
    };

    public void AddSource(string cardId, SourceRef s)
    {
        string? book = s.ExcerptId is not null ? Db.Scalar("SELECT book_id FROM excerpts WHERE id=$0", s.ExcerptId) as string
                     : s.ThoughtId is not null ? Db.Scalar("SELECT book_id FROM thoughts WHERE id=$0", s.ThoughtId) as string : null;
        Db.Upsert("card_sources", Ids.New(), ("card_id", cardId), ("excerpt_id", s.ExcerptId), ("thought_id", s.ThoughtId), ("book_id", book), ("created_at", Now));
    }

    /// <summary>Edits one sentence of a card. The author follows <see cref="Rules.AuthorAfterEdit"/>; the old text goes to revisions.</summary>
    public void EditCard(string id, string field, string text, string reason = "")
    {
        if (field is not ("claim" or "body" or "principle" or "limits" or "relation_to_me" or "kind")) throw new ArgumentException(field);
        string before = S(Db.Scalar($"SELECT {field} FROM cards WHERE id=$0", id));
        if (before == text.Trim()) return;
        Db.Tx(() =>
        {
            Db.Upsert("cards", id, new Dictionary<string, object?> { [field] = text.Trim(), ["updated_at"] = Now }, reason);
            if (field != "kind") SetAuthor("cards", id, field, Rules.AuthorAfterEdit(AuthorOf("cards", id, field) ?? Core.Author.Me, true));
        });
    }

    /// <summary>The AI's principle draft lives in its own column and is labelled AI; it never overwrites my sentence.</summary>
    public void SetPrincipleDraft(string cardId, string draft, string model) => Db.Tx(() =>
    {
        Db.Upsert("cards", cardId, ("principle_draft", draft.Trim()));
        SetAuthor("cards", cardId, "principle_draft", Core.Author.Ai, model);
    });

    /// <summary>I take the AI's draft as my principle: it stays marked as AI until I change a word.</summary>
    public void AdoptPrincipleDraft(string cardId) => Db.Tx(() =>
    {
        string draft = S(Db.Scalar("SELECT principle_draft FROM cards WHERE id=$0", cardId));
        if (draft.Length == 0) return;
        Db.Upsert("cards", cardId, ("principle", draft), ("updated_at", Now));
        SetAuthor("cards", cardId, "principle", Core.Author.Ai);
    });

    public void SetAuthor(string entity, string id, string field, string author, string model = "") =>
        Db.Upsert("field_author", $"{entity}/{id}/{field}", ("entity", entity), ("entity_id", id), ("field", field), ("author", author), ("model", model), ("updated_at", Now));

    public string? AuthorOf(string entity, string id, string field) =>
        Db.Scalar("SELECT author FROM field_author WHERE id=$0", $"{entity}/{id}/{field}") as string;

    public List<Card> Cards(bool includeArchived = false)
    {
        var books = Db.Rows("SELECT card_id, book_id FROM card_sources WHERE deleted_at IS NULL AND book_id IS NOT NULL")
            .GroupBy(r => S(r["card_id"])).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(r => S(r["book_id"])).Distinct().ToList());
        return Db.Rows($"SELECT * FROM cards WHERE deleted_at IS NULL{(includeArchived ? "" : " AND archived_at IS NULL")} ORDER BY created_at DESC")
            .Select(r => new Card(S(r["id"]), S(r["kind"]), S(r["claim"]), S(r["body"]), S(r["principle"]), S(r["limits"]), S(r["relation_to_me"]),
                books.GetValueOrDefault(S(r["id"])) ?? [], S(r["created_at"]), S(r["updated_at"])) { PrincipleDraft = S(r["principle_draft"]) }).ToList();
    }

    public Card? Card(string id) => Cards(true).FirstOrDefault(c => c.Id == id);

    public sealed record SourceView(string Text, string BookTitle, string Page, string Kind);

    public List<SourceView> Sources(string cardId) => Db.Rows("""
        SELECT COALESCE(e.text, t.text) AS text, b.title, COALESCE(e.page, t.page) AS page, CASE WHEN e.id IS NOT NULL THEN 'excerpt' ELSE t.kind END AS kind
        FROM card_sources s LEFT JOIN excerpts e ON e.id = s.excerpt_id LEFT JOIN thoughts t ON t.id = s.thought_id LEFT JOIN books b ON b.id = s.book_id
        WHERE s.card_id = $0 AND s.deleted_at IS NULL
        """, cardId).Select(r => new SourceView(S(r["text"]), S(r["title"]), S(r["page"]), S(r["kind"]))).ToList();

    public List<Revision> Revisions(string entityId) =>
        Db.Rows("SELECT * FROM revisions WHERE entity_id=$0 ORDER BY created_at", entityId)
          .Select(r => new Revision(S(r["id"]), S(r["entity"]), S(r["entity_id"]), S(r["field"]), S(r["old"]), S(r["new"]), S(r["reason"]), S(r["created_at"]))).ToList();

    public List<Revision> AllRevisions() =>
        Db.Rows("SELECT * FROM revisions ORDER BY created_at")
          .Select(r => new Revision(S(r["id"]), S(r["entity"]), S(r["entity_id"]), S(r["field"]), S(r["old"]), S(r["new"]), S(r["reason"]), S(r["created_at"]))).ToList();

    /// <summary>Trash: hidden now, deleted from view; an insight built on it keeps its sentences and shows "삭제된 카드".</summary>
    public void DeleteCard(string id) => Db.SoftDelete("cards", id);

    // ───────────────────────── links and insights

    public List<Link> Links() => Db.Rows("SELECT * FROM links WHERE deleted_at IS NULL ORDER BY created_at")
        .Select(r => new Link(S(r["id"]), S(r["a_id"]), S(r["b_id"]), S(r["relation"]), S(r["reason"]), S(r["breaks_at"]), S(r["origin"]), S(r["created_at"]))).ToList();

    public string AddLink(string aId, string bId, string relation, string reason, string breaksAt = "", string origin = "manual")
    {
        if (Rules.Link(aId, bId, relation, reason, Links()) is { } err) throw new RuleException(err);
        string id = Ids.New();
        Db.Upsert("links", id, ("a_id", aId), ("b_id", bId), ("relation", relation), ("reason", reason.Trim()), ("breaks_at", breaksAt.Trim()),
            ("origin", origin), ("created_at", Now), ("updated_at", Now));
        return id;
    }

    public List<Insight> Insights()
    {
        var src = Db.Rows("SELECT insight_id, card_id FROM insight_sources WHERE deleted_at IS NULL").GroupBy(r => S(r["insight_id"]))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(r => S(r["card_id"])).ToList());
        return Db.Rows("SELECT * FROM insights WHERE deleted_at IS NULL ORDER BY created_at DESC")
            .Select(r => new Insight(S(r["id"]), S(r["kind"]), S(r["claim"]), S(r["body"]), S(r["novelty"]), src.GetValueOrDefault(S(r["id"])) ?? [], S(r["author"]), S(r["created_at"]))).ToList();
    }

    public string CreateInsight(string kind, string claim, string body, string novelty, IReadOnlyList<string> cardIds, string author = Core.Author.Me)
    {
        var material = Cards(true).Where(c => cardIds.Contains(c.Id)).ToList();
        if (Rules.Insight(claim, novelty, material) is { } err) throw new RuleException(err);
        return Db.Tx(() =>
        {
            string id = Ids.New();
            Db.Upsert("insights", id, ("kind", kind), ("claim", claim.Trim()), ("body", body.Trim()), ("novelty", novelty.Trim()), ("author", author), ("created_at", Now), ("updated_at", Now));
            foreach (var c in cardIds.Distinct()) Db.Upsert("insight_sources", Ids.New(), ("insight_id", id), ("card_id", c));
            EnsureRecall("insights", id);
            return id;
        });
    }

    // ───────────────────────── suggestions (the games)

    public List<Suggestion> Suggestions() => Db.Rows("SELECT * FROM suggestions ORDER BY shown_at").Select(ToSuggestion).ToList();

    private static Suggestion ToSuggestion(Dictionary<string, object?> r) =>
        new(S(r["id"]), S(r["engine"]), S(r["a_id"]), S(r["b_id"]), D(r["score"]), S(r["shown_at"]), S(r["my_answer"]), N(r["ai_opened_at"]),
            S(r["outcome"]), S(r["reject_reason"]), N(r["decided_at"]));

    public List<Suggestion> Today(string day) => Db.Rows("SELECT * FROM suggestions WHERE day=$0 ORDER BY shown_at", day).Select(ToSuggestion).ToList();

    public string RecordSuggestion(Pair p, string day)
    {
        string id = Ids.New();
        Db.Upsert("suggestions", id, ("engine", p.Engine), ("a_id", p.AId), ("b_id", p.BId), ("score", p.Score), ("why", p.Why), ("day", day),
            ("shown_at", Now), ("my_answer", ""), ("outcome", ""), ("reject_reason", ""));
        return id;
    }

    public string Why(string suggestionId) => S(Db.Scalar("SELECT why FROM suggestions WHERE id=$0", suggestionId));

    public void SaveAnswer(string suggestionId, string myAnswer, string differs = "", string novelty = "") =>
        Db.Upsert("suggestions", suggestionId, ("my_answer", myAnswer.Trim()), ("differs", differs.Trim()), ("novelty", novelty.Trim()));

    /// <summary>Records that the AI's view was opened. Refused while my own answer is empty (P2).</summary>
    public void OpenAi(string suggestionId)
    {
        string mine = S(Db.Scalar("SELECT my_answer FROM suggestions WHERE id=$0", suggestionId));
        if (Rules.OpenAi(mine) is { } err) throw new RuleException(err);
        if (Db.Scalar("SELECT ai_opened_at FROM suggestions WHERE id=$0", suggestionId) is null) Db.Upsert("suggestions", suggestionId, ("ai_opened_at", Now));
    }

    public void Decide(string suggestionId, string outcome, string rejectReason = "")
    {
        if (outcome is not ("link" or "insight" or "reject" or "later")) throw new ArgumentException(outcome);
        Db.Upsert("suggestions", suggestionId, ("outcome", outcome), ("reject_reason", rejectReason), ("decided_at", Now));
    }

    // ───────────────────────── questions (화두)

    public sealed record Question(string Id, string Text, int Position, bool Active);

    public List<Question> Questions() => Db.Rows("SELECT * FROM questions WHERE deleted_at IS NULL ORDER BY position")
        .Select(r => new Question(S(r["id"]), S(r["text"]), I(r["position"]), I(r["active"]) == 1)).ToList();

    public string AddQuestion(string text)
    {
        if (Questions().Count(q => q.Active) >= QuestionEngine.MaxActive) throw new RuleException($"화두는 {QuestionEngine.MaxActive}개까지입니다. 하나를 내려놓으세요.");
        string id = Ids.New();
        Db.Upsert("questions", id, ("text", text.Trim()), ("position", Questions().Count), ("active", 1), ("created_at", Now));
        return id;
    }

    public void SetQuestionActive(string id, bool active)
    {
        if (active && Questions().Count(q => q.Active) >= QuestionEngine.MaxActive) throw new RuleException($"화두는 {QuestionEngine.MaxActive}개까지입니다.");
        Db.Upsert("questions", id, ("active", active));
    }

    public void RecordQuestionHit(string questionId, string cardId, double score)
    {
        string id = $"{questionId}/{cardId}";
        if (Db.Scalar("SELECT 1 FROM question_hits WHERE id=$0", id) is null)
            Db.Upsert("question_hits", id, ("question_id", questionId), ("card_id", cardId), ("score", score), ("verdict", ""), ("created_at", Now));
    }

    public List<(string CardId, double Score, string Verdict)> QuestionHits(string questionId) =>
        Db.Rows("SELECT * FROM question_hits WHERE question_id=$0 ORDER BY score DESC", questionId).Select(r => (S(r["card_id"]), D(r["score"]), S(r["verdict"]))).ToList();

    public void JudgeQuestionHit(string questionId, string cardId, string verdict) => Db.Upsert("question_hits", $"{questionId}/{cardId}", ("verdict", verdict));

    // ───────────────────────── recall (떠올리기)

    public sealed record RecallItem(string Id, string Entity, string EntityId, string Prompt, RecallState State);

    private void EnsureRecall(string entity, string entityId)
    {
        string id = $"{entity}/{entityId}";
        if (Db.Scalar("SELECT 1 FROM recall_items WHERE id=$0", id) is not null) return;
        Db.Upsert("recall_items", id, ("entity", entity), ("entity_id", entityId), ("prompt", ""), ("stability", 0.0), ("difficulty", 0.0), ("reps", 0),
            ("lapses", 0), ("last_review", null), ("due_at", Db.Now(Db.Clock().AddDays(1))));
    }

    private RecallItem ToRecall(Dictionary<string, object?> r) =>
        new(S(r["id"]), S(r["entity"]), S(r["entity_id"]), S(r["prompt"]),
            new RecallState(D(r["stability"]), D(r["difficulty"]), I(r["reps"]), I(r["lapses"]),
                N(r["last_review"]) is { } lr ? DateTime.Parse(lr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : null,
                DateTime.Parse(S(r["due_at"]), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)));

    public List<RecallItem> DueRecalls(int max = 10)
    {
        string now = Now;
        return Db.Rows("""
            SELECT r.* FROM recall_items r
            LEFT JOIN cards c ON r.entity='cards' AND c.id=r.entity_id
            LEFT JOIN insights i ON r.entity='insights' AND i.id=r.entity_id
            WHERE r.deleted_at IS NULL AND r.due_at <= $0 AND COALESCE(c.deleted_at, i.deleted_at) IS NULL AND COALESCE(c.id, i.id) IS NOT NULL
            ORDER BY r.due_at LIMIT $1
            """, now, max).Select(ToRecall).ToList();
    }

    public void Review(string itemId, Grade grade, string answer)
    {
        var item = Db.Rows("SELECT * FROM recall_items WHERE id=$0", itemId).Select(ToRecall).Single();
        var next = Fsrs.Review(item.State, grade, Db.Clock());
        Db.Tx(() =>
        {
            Db.Upsert("recall_items", itemId, ("stability", next.Stability), ("difficulty", next.Difficulty), ("reps", next.Reps), ("lapses", next.Lapses),
                ("last_review", Db.Now(next.LastReview!.Value)), ("due_at", Db.Now(next.Due)));
            Db.Upsert("recall_log", Ids.New(), ("item_id", itemId), ("grade", (int)grade), ("answer", answer.Trim()), ("reviewed_at", Now));
        });
    }

    /// <summary>Cards recalled at least once with Good or Easy (a condition of 🌳).</summary>
    public HashSet<string> RecalledCards() => Db.Rows("""
        SELECT DISTINCT r.entity_id FROM recall_log l JOIN recall_items r ON r.id = l.item_id WHERE r.entity='cards' AND l.grade >= 3
        """).Select(r => S(r["entity_id"])).ToHashSet();

    // ───────────────────────── practice and reflection (체화)

    public string AddPractice(string cardOrInsightId, string ifText, string thenText, DateTime checkOn)
    {
        if (string.IsNullOrWhiteSpace(ifText) || string.IsNullOrWhiteSpace(thenText)) throw new RuleException("\"만약 ~하면, 나는 ~한다\"의 두 칸을 모두 쓰세요.");
        string id = Ids.New();
        string entity = Db.Scalar("SELECT 1 FROM cards WHERE id=$0", cardOrInsightId) is not null ? "cards" : "insights";
        Db.Upsert("practices", id, ("entity", entity), ("entity_id", cardOrInsightId), ("if_text", ifText.Trim()), ("then_text", thenText.Trim()),
            ("check_on", checkOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("status", "open"), ("created_at", Now));
        return id;
    }

    public List<Practice> Practices(bool dueOnly = false)
    {
        string today = Now[..10];
        return Db.Rows($"SELECT * FROM practices WHERE deleted_at IS NULL{(dueOnly ? " AND status='open' AND check_on <= $0" : "")} ORDER BY check_on", today)
            .Select(r => new Practice(S(r["id"]), S(r["entity_id"]), S(r["if_text"]), S(r["then_text"]), S(r["check_on"]), S(r["status"]))).ToList();
    }

    /// <summary>
    /// 회고: what happened when I tried it. When the experience changes where the card holds, the card's limits are rewritten and the old
    /// text is kept as a revision whose reason starts with "회고" — this loop is what the plan calls wisdom (지혜 고리 지표).
    /// </summary>
    public string Reflect(string practiceId, string result, string whatChanged, string? newLimits)
    {
        var p = Practices().First(x => x.Id == practiceId);
        return Db.Tx(() =>
        {
            string id = Ids.New();
            Db.Upsert("reflections", id, ("practice_id", practiceId), ("result", result.Trim()), ("what_changed", whatChanged.Trim()), ("created_at", Now));
            Db.Upsert("practices", practiceId, ("status", "done"));
            if (newLimits is not null && Db.Scalar("SELECT 1 FROM cards WHERE id=$0", p.EntityId) is not null)
                EditCard(p.EntityId, "limits", newLimits, "회고: " + Text.Short(result.Trim(), 60));
            return id;
        });
    }

    public HashSet<string> VerifiedCards() => Db.Rows("""
        SELECT DISTINCT p.entity_id FROM reflections r JOIN practices p ON p.id = r.practice_id WHERE p.entity='cards'
        """).Select(r => S(r["entity_id"])).ToHashSet();

    // ───────────────────────── chapters (나의 책) and issues (주간호)

    public List<Chapter> Chapters()
    {
        var items = Db.Rows("SELECT * FROM chapter_items WHERE deleted_at IS NULL ORDER BY position").GroupBy(r => S(r["chapter_id"]))
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ChapterItem>)g.Select(r => new ChapterItem(S(r["entity"]), S(r["entity_id"]), I(r["position"]))).ToList());
        return Db.Rows("SELECT * FROM chapters WHERE deleted_at IS NULL ORDER BY position")
            .Select(r => new Chapter(S(r["id"]), S(r["title"]), I(r["position"]), S(r["outline"]), S(r["body"]), I(r["locked"]) == 1, items.GetValueOrDefault(S(r["id"])) ?? [])).ToList();
    }

    public string AddChapter(string title, IEnumerable<(string Kind, string Id)> items)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new RuleException("장 제목을 쓰세요.");
        return Db.Tx(() =>
        {
            string id = Ids.New();
            Db.Upsert("chapters", id, ("title", title.Trim()), ("position", Chapters().Count), ("outline", ""), ("body", ""), ("locked", 0), ("created_at", Now), ("updated_at", Now));
            int pos = 0;
            foreach (var (kind, eid) in items) Db.Upsert("chapter_items", Ids.New(), ("chapter_id", id), ("entity", kind), ("entity_id", eid), ("position", pos++));
            return id;
        });
    }

    public void AddChapterItem(string chapterId, string kind, string entityId)
    {
        var ch = Chapters().First(c => c.Id == chapterId);
        if (ch.Items.Any(i => i.EntityId == entityId)) return;
        Db.Upsert("chapter_items", Ids.New(), ("chapter_id", chapterId), ("entity", kind), ("entity_id", entityId), ("position", ch.Items.Count));
    }

    public void SaveChapter(string id, string title, string outline, string body)
    {
        if (Chapters().First(c => c.Id == id).Locked) throw new RuleException("잠긴 장입니다. 잠금을 풀고 고치세요.");
        Db.Upsert("chapters", id, ("title", title.Trim()), ("outline", outline), ("body", body), ("updated_at", Now));
    }

    public void LockChapter(string id, bool locked) => Db.Upsert("chapters", id, ("locked", locked));

    public string SaveIssue(DateTime weekStart, string body, string note)
    {
        string id = "week-" + weekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Db.Upsert("issues", id, ("week_start", weekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), ("body", body), ("note", note), ("created_at", Now));
        return id;
    }

    public List<(string WeekStart, string Body)> Issues() => Db.Rows("SELECT week_start, body FROM issues ORDER BY week_start DESC").Select(r => (S(r["week_start"]), S(r["body"]))).ToList();

    // ───────────────────────── the engines' view and metrics

    public Library Library(IReadOnlyDictionary<(string, string), float[]>? vectors = null) => new()
    {
        Books = Books(), Cards = Cards(), Links = Links(), Suggestions = Suggestions(), Now = Db.Clock(),
        Vectors = vectors ?? new Dictionary<(string, string), float[]>(),
    };

    public Metrics Metrics()
    {
        var lib = Library();
        var insights = Insights();
        var excerpts = Db.Rows("SELECT id, book_id, page FROM excerpts WHERE deleted_at IS NULL").Select(r => new ExcerptRef(S(r["id"]), N(r["book_id"]), S(r["page"]))).ToList();
        var used = Db.Rows("SELECT DISTINCT excerpt_id FROM card_sources WHERE deleted_at IS NULL AND excerpt_id IS NOT NULL").Select(r => S(r["excerpt_id"])).ToHashSet();
        // the last time each insight was used again: a link from its cards, a practice, a chapter, a recall
        var lastUsed = new Dictionary<string, DateTime>();
        void Touch(string id, string? at)
        {
            if (at is null || !DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d)) return;
            if (!lastUsed.TryGetValue(id, out var cur) || d > cur) lastUsed[id] = d;
        }
        foreach (var i in insights)
        {
            DateTime.TryParse(i.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var created);
            foreach (var l in lib.Links.Where(l => (i.CardIds.Contains(l.AId) || i.CardIds.Contains(l.BId))))
                if (DateTime.TryParse(l.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var d) && d > created) Touch(i.Id, l.CreatedAt);
        }
        foreach (var r in Db.Rows("SELECT entity_id, created_at FROM practices WHERE entity='insights'")) Touch(S(r["entity_id"]), N(r["created_at"]));
        foreach (var r in Db.Rows("SELECT ci.entity_id, c.updated_at FROM chapter_items ci JOIN chapters c ON c.id=ci.chapter_id WHERE ci.entity='insight'")) Touch(S(r["entity_id"]), N(r["updated_at"]));
        foreach (var r in Db.Rows("SELECT ri.entity_id, l.reviewed_at FROM recall_log l JOIN recall_items ri ON ri.id=l.item_id WHERE ri.entity='insights'")) Touch(S(r["entity_id"]), N(r["reviewed_at"]));
        return MetricsCalc.Compute(lib, insights, excerpts, used, AllRevisions(), lastUsed, Db.Clock());
    }

    // ───────────────────────── search

    /// <summary>Letter search over cards and excerpts. Trigram full-text for 3+ letters, LIKE for shorter words (구현 계획 3절).</summary>
    public List<(string Kind, string Id, string Text)> SearchText(string query, int limit = 50)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        if (Db.HasTrigram && query.Length >= 3)
        {
            string q = "\"" + query.Replace("\"", "\"\"") + "\"";
            var cards = Db.Rows("SELECT f.card_id AS id, c.claim AS text FROM fts_cards f JOIN cards c ON c.id=f.card_id WHERE fts_cards MATCH $0 ORDER BY bm25(fts_cards) LIMIT $1", q, limit)
                .Select(r => ("card", S(r["id"]), S(r["text"])));
            var ex = Db.Rows("SELECT f.excerpt_id AS id, e.text AS text FROM fts_excerpts f JOIN excerpts e ON e.id=f.excerpt_id WHERE fts_excerpts MATCH $0 ORDER BY bm25(fts_excerpts) LIMIT $1", q, limit)
                .Select(r => ("excerpt", S(r["id"]), S(r["text"])));
            return cards.Concat(ex).Take(limit).ToList();
        }
        string like = "%" + query.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var c2 = Db.Rows("""
            SELECT id, claim AS text FROM cards WHERE deleted_at IS NULL AND (claim LIKE $0 ESCAPE '\' OR body LIKE $0 ESCAPE '\' OR principle LIKE $0 ESCAPE '\' OR limits LIKE $0 ESCAPE '\') LIMIT $1
            """, like, limit).Select(r => ("card", S(r["id"]), S(r["text"])));
        var e2 = Db.Rows("SELECT id, text FROM excerpts WHERE deleted_at IS NULL AND text LIKE $0 ESCAPE '\\' LIMIT $1", like, limit).Select(r => ("excerpt", S(r["id"]), S(r["text"])));
        return c2.Concat(e2).Take(limit).ToList();
    }
}

/// <summary>A rule of the app was broken; the message is for the user.</summary>
public sealed class RuleException(string message) : Exception(message);
