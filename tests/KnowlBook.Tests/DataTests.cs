using System.IO.Compression;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.Tests;

public class DataTests
{
    /// <summary>Runs a day of every kind of write the screens make.</summary>
    private static void Workload(TempDb t)
    {
        var s = t.Store;
        var (a, b, ca, cb) = t.TwoBooks();
        t.Tick();
        s.SavePieces(a, EntryParser.Parse(["> 발췌 하나 p.3", "! 깨달음", "? 질문"]));
        s.RegisterFromMemory(b, ["남은 생각 1", "남은 생각 2", ""]);
        s.EditCard(ca, "limits", "회복력이 큰 생태계에는 맞지 않는다", "고침");
        s.SetPrincipleDraft(cb, "초안 원리", "fake");
        string link = s.AddLink(ca, cb, Relation.Analogy, "둘 다 작은 손실을 막는다");
        string ins = s.CreateInsight("claim", "작은 실패는 시스템의 백신이다", "본문", "백신이라는 관점", [ca, cb]);
        var sug = s.RecordSuggestion(new Pair(ca, cb, Engine.E2, 0.7, "원리"), "2026-12-01");
        s.SaveAnswer(sug, "둘 다 손실을 막는다");
        s.OpenAi(sug);
        s.Decide(sug, "insight");
        string q = s.AddQuestion("왜 작은 실패가 필요한가?");
        s.RecordQuestionHit(q, ca, 0.7);
        string p = s.AddPractice(ca, "작은 문제가 보이면", "덮지 않고 공유한다", t.Time.AddDays(7));
        t.Tick(60 * 24 * 8);
        s.Reflect(p, "공유했더니 큰 문제가 줄었다", "팀에서도 맞았다", "다만 신뢰가 없는 팀에서는 맞지 않는다");
        foreach (var due in s.DueRecalls()) s.Review(due.Id, Grade.Good, "답");
        string ch = s.AddChapter("작은 실패", [("insight", ins), ("card", ca)]);
        s.SaveChapter(ch, "작은 실패", "", $"작은 실패가 필요하다 {Citations.Tag("insight", ins)}\n\n그러나 반론도 있다 {Citations.Tag("card", cb)}");
        s.Graduate(a, "실패를 다르게 보게 되었다");
        s.UpdateBook(b, ("status", BookStatus.Done));
        s.SaveIssue(WeeklyIssue.WeekStart(t.Time), WeeklyIssue.Build(WeeklyIssue.WeekStart(t.Time), s.Library(), s.Insights()), "");
        s.DeleteCard(cb);
    }

    [Fact]
    public void Replaying_the_change_log_into_an_empty_database_gives_the_same_state()
    {
        using var t = new TempDb();
        Workload(t);
        using var empty = t.Open("replica.db");
        empty.Replay(t.Db.Changes());
        Assert.Equal(t.Db.Snapshot(), empty.Snapshot());
    }

    [Fact]
    public void Unchanged_fields_are_not_logged_and_unknown_columns_are_refused()
    {
        using var t = new TempDb();
        string id = t.Store.AddBook("책");
        long before = t.Db.Changes().Count;
        t.Db.Upsert("books", id, ("title", "책"));
        Assert.Equal(before, t.Db.Changes().Count);
        Assert.Throws<ArgumentException>(() => t.Db.Upsert("books", id, ("titel", "x")));
        Assert.Throws<ArgumentException>(() => t.Db.Upsert("nothing", id, ("title", "x")));
    }

    [Fact]
    public void The_markdown_copy_alone_restores_the_content()
    {
        using var t = new TempDb();
        Workload(t);
        string dir = Path.Combine(t.Dir, "copy");
        Assert.True(MarkdownCopy.Export(t.Db, dir) > 3);
        Assert.Contains("작은 불을 막을수록", File.ReadAllText(Directory.GetFiles(Path.Combine(dir, "cards"))[0]) + string.Concat(Directory.GetFiles(Path.Combine(dir, "cards")).Select(File.ReadAllText)));
        using var fresh = t.Open("restored.db");
        MarkdownCopy.Restore(dir, fresh);
        Assert.Equal(t.Db.Snapshot(), fresh.Snapshot());
    }

    [Fact]
    public void Store_refuses_what_the_rules_refuse()
    {
        using var t = new TempDb();
        var s = t.Store;
        var (a, _, ca, cb) = t.TwoBooks();
        Assert.Throws<RuleException>(() => s.AddLink(ca, cb, Relation.Support, ""));
        string e2 = s.AddExcerpt(a, "같은 책의 다른 발췌");
        string c3 = s.CreateCard(new("claim", "같은 책 주장", "내 말", "", "", ""), [new(e2, null)]);
        Assert.Throws<RuleException>(() => s.CreateInsight("claim", "통찰", "", "새것", [ca, c3]));
        string sug = s.RecordSuggestion(new Pair(ca, cb, Engine.E1, 0, ""), "2026-12-01");
        Assert.Throws<RuleException>(() => s.OpenAi(sug));
        Assert.Throws<RuleException>(() => s.CreateCard(new("claim", "", "x", "", "", ""), [new(e2, null)]));
    }

    [Fact]
    public void Edits_keep_revisions_and_authors()
    {
        using var t = new TempDb();
        var (_, _, ca, cb) = t.TwoBooks();
        t.Store.EditCard(ca, "claim", "새 주장", "생각이 바뀜");
        var rev = t.Store.Revisions(ca).Single();
        Assert.Equal(("claim", "작은 불을 막을수록 큰불이 준비된다", "생각이 바뀜"), (rev.Field, rev.Old, rev.Reason));
        t.Store.SetPrincipleDraft(cb, "AI 원리", "m");
        Assert.Equal(Author.Ai, t.Store.AuthorOf("cards", cb, "principle_draft"));
        Assert.Equal("작은 실패를 막으면 위험이 쌓여 큰 붕괴가 온다", t.Store.Card(cb)!.Principle);      // my sentence untouched
        string e = t.Store.AddExcerpt(null, "미분류");
        string c = t.Store.CreateCard(new("claim", "주장", "내 말", "", "", ""), [new(e, null)]);
        t.Store.SetPrincipleDraft(c, "AI 원리", "m");
        t.Store.AdoptPrincipleDraft(c);
        Assert.Equal(Author.Ai, t.Store.AuthorOf("cards", c, "principle"));
        t.Store.EditCard(c, "principle", "AI 원리를 고침");
        Assert.Equal(Author.AiEdited, t.Store.AuthorOf("cards", c, "principle"));
    }

    [Fact]
    public void Search_finds_letters_in_cards_and_excerpts_with_short_words_too()
    {
        using var t = new TempDb();
        t.TwoBooks();
        Assert.Contains(t.Store.SearchText("큰불이"), r => r.Kind == "card");
        Assert.Contains(t.Store.SearchText("청구서"), r => r.Kind == "excerpt");
        Assert.Contains(t.Store.SearchText("숲"), r => r.Kind == "excerpt");         // one letter: LIKE
        Assert.Empty(t.Store.SearchText("없는말없는말"));
    }

    [Fact]
    public void Search_over_a_thousand_cards_takes_under_300ms()
    {
        using var t = new TempDb();
        string book = t.Store.AddBook("큰 책");
        t.Db.Tx(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                string e = t.Store.AddExcerpt(book, $"발췌 {i} 문장은 여러 단어로 이루어져 있다 {i % 37}");
                t.Store.CreateCard(new("claim", $"주장 {i} 작은 손실 {i % 13}", $"내 말로 쓴 본문 {i} 위험 {i % 17}", "", "", ""), [new(e, null)]);
            }
        });
        t.Store.SearchText("작은 손실");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var hits = t.Store.SearchText("손실 7");
        var hits2 = t.Store.SearchText("위");
        sw.Stop();
        Assert.NotEmpty(hits);
        Assert.NotEmpty(hits2);
        Assert.True(sw.ElapsedMilliseconds < 300, sw.ElapsedMilliseconds + "ms");
    }

    [Fact]
    public void Reflection_rewrites_limits_and_counts_as_a_wisdom_loop()
    {
        using var t = new TempDb();
        var (_, _, ca, _) = t.TwoBooks();
        string p = t.Store.AddPractice(ca, "작은 문제가 보이면", "공유한다", t.Time.AddDays(3));
        Assert.Empty(t.Store.Practices(dueOnly: true));
        t.Tick(60 * 24 * 4);
        Assert.Single(t.Store.Practices(dueOnly: true));
        t.Store.Reflect(p, "해 보니 맞았다", "신뢰가 필요", "신뢰 없는 팀에서는 맞지 않는다");
        Assert.Equal("신뢰 없는 팀에서는 맞지 않는다", t.Store.Card(ca)!.Limits);
        var rev = t.Store.Revisions(ca).Single(r => r.Field == "limits");
        Assert.StartsWith("회고", rev.Reason);
        Assert.Equal(1, t.Store.Metrics().WisdomLoopsThisMonth);
        Assert.Contains(ca, t.Store.VerifiedCards());
    }

    [Fact]
    public void Graduation_needs_a_sentence_a_card_and_a_link_to_another_book()
    {
        using var t = new TempDb();
        var (a, _, ca, cb) = t.TwoBooks();
        t.Store.UpdateBook(a, ("status", BookStatus.Done));
        Assert.Contains(a, t.Store.Library().LonelyBooks);
        var g = t.Store.Graduate(a, "실패를 다르게 본다");
        Assert.False(g.Complete);
        t.Store.AddLink(ca, cb, Relation.Analogy, "같은 원리");
        Assert.True(t.Store.Graduate(a, "실패를 다르게 본다").Complete);
        Assert.NotNull(t.Store.Book(a)!.GraduatedAt);
        Assert.DoesNotContain(a, t.Store.Library().LonelyBooks);
    }

    [Fact]
    public void Old_inbox_items_are_put_away_quietly()
    {
        using var t = new TempDb();
        string b = t.Store.AddBook("책");
        t.Store.AddExcerpt(b, "오래된 발췌");
        t.Tick(60 * 24 * 31);
        t.Store.AddExcerpt(b, "새 발췌");
        Assert.Equal(1, t.Store.ArchiveOldInbox());
        Assert.Equal("새 발췌", t.Store.Pieces(inboxOnly: true).Single().Text);
    }

    [Fact]
    public void A_chapter_exports_with_every_citation_traced_to_book_and_page()
    {
        using var t = new TempDb();
        var (_, _, ca, cb) = t.TwoBooks();
        string ins = t.Store.CreateInsight("claim", "작은 실패는 백신이다", "", "백신", [ca, cb]);
        string ch = t.Store.AddChapter("1장", [("insight", ins)]);
        t.Store.SaveChapter(ch, "1장 작은 실패", "", $"작은 실패가 필요하다 {Citations.Tag("insight", ins)}\n\n숲도 그렇다 {Citations.Tag("card", ca)}");
        var m = ChapterExport.Build(t.Store.Chapters().Single(), t.Store);
        Assert.Contains("[1]", m.Paragraphs[0]);
        Assert.Contains("『숲의 책』 41쪽", m.Notes[0]);
        Assert.Contains("『금융위기의 책』 210쪽", m.Notes[0]);
        Assert.Equal(2, m.Bibliography.Count);
        string docx = Path.Combine(t.Dir, "ch.docx");
        ChapterExport.Docx(m, docx);
        using var zip = ZipFile.OpenRead(docx);
        string xml = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
        Assert.Contains("41쪽", xml);
        Assert.Contains("참고문헌", xml);
        Assert.Contains("숲의 책", ChapterExport.Markdown(m));
        t.Store.LockChapter(ch, true);
        Assert.Throws<RuleException>(() => t.Store.SaveChapter(ch, "x", "", "y"));
    }

    [Fact]
    public void The_editor_points_at_problems()
    {
        using var t = new TempDb();
        var (_, _, ca, cb) = t.TwoBooks();
        string ch = t.Store.AddChapter("장", [("card", ca), ("card", cb)]);
        t.Store.SaveChapter(ch, "장", "", "근거 없는 문단\n\n두 번째 문단 " + Citations.Tag("card", ca));
        var notes = Editor.Review(t.Store.Chapters().Single(), t.Store.Library(), t.Store.Insights());
        Assert.Contains(notes, n => n.Contains("근거"));
        Assert.Contains(notes, n => n.Contains("반론"));
        Assert.Contains(notes, n => n.Contains("한계 조건"));
    }

    [Fact]
    public void Insights_gathering_from_three_books_suggest_a_chapter()
    {
        using var t = new TempDb();
        var (a, b, ca, cb) = t.TwoBooks();
        string c3book = t.Store.AddBook("셋째 책");
        string e = t.Store.AddExcerpt(c3book, "셋째 발췌", "5");
        string cc = t.Store.CreateCard(new("claim", "셋째 주장", "내 말", "", "", ""), [new(e, null)]);
        t.Store.CreateInsight("claim", "통찰1", "", "새", [ca, cb]);
        t.Store.CreateInsight("claim", "통찰2", "", "새", [cb, cc]);
        Assert.Empty(Editor.ChapterCandidates(t.Store.Insights(), t.Store.Library(), []));
        t.Store.CreateInsight("claim", "통찰3", "", "새", [cc, ca]);
        Assert.Single(Editor.ChapterCandidates(t.Store.Insights(), t.Store.Library(), []));
    }

    [Fact]
    public void Weekly_issue_lists_the_week()
    {
        using var t = new TempDb();
        var (_, _, ca, cb) = t.TwoBooks();
        t.Store.AddLink(ca, cb, Relation.Tension, "둘이 부딪힌다");
        string md = WeeklyIssue.Build(WeeklyIssue.WeekStart(t.Time), t.Store.Library(), t.Store.Insights());
        Assert.Contains("새 카드 2", md);
        Assert.Contains("풀리지 않은 긴장 1", md);
    }

    [Fact]
    public void Backup_copies_the_database()
    {
        using var t = new TempDb();
        t.TwoBooks();
        string file = t.Db.Backup(Path.Combine(t.Dir, "backups"));
        using var copy = new Db(file);
        Assert.Equal(t.Db.Snapshot(), copy.Snapshot());
    }

    [Fact]
    public void Metrics_are_recomputed_from_raw_tables()
    {
        using var t = new TempDb();
        var (a, _, ca, cb) = t.TwoBooks();
        t.Store.AddLink(ca, cb, Relation.Analogy, "같은 원리");
        var m = t.Store.Metrics();
        Assert.Equal(1.0, m.CrossBookLinkRate);
        Assert.Equal(1.0, m.DigestRate);
        t.Store.AddExcerpt(a, "안 쓴 발췌");
        Assert.Equal(2.0 / 3, t.Store.Metrics().DigestRate, 3);
    }
}
