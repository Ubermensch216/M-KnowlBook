using System.Windows;
using System.Windows.Controls;
using KnowlBook.Ai;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.App;

/// <summary>
/// 소화 (기획서 3절 ②): the excerpt starts folded so the card is written from memory, then mine and the book's are shown side by side.
/// When stuck, questions come first — fixed ones, then (optionally) the local model's — never an answer.
/// </summary>
internal static class CardEditor
{
    private static readonly (string Key, string Label)[] Kinds = [("claim", "주장"), ("concept", "개념"), ("method", "방법"), ("scene", "장면")];

    public static string? Open(AppHost host, Window owner, IReadOnlyList<Store.SourceRef> sources, string? cardId = null)
    {
        var s = host.Store;
        var existing = cardId is null ? null : s.Card(cardId);
        var w = Ui.Dialog(owner, existing is null ? "지식 카드 쓰기" : "카드 고치기", 760, 820);
        var stack = new StackPanel();

        var sourceTexts = existing is not null ? s.Sources(existing.Id).Select(x => (x.Text, x.BookTitle, x.Page)).ToList()
            : sources.Select(r =>
            {
                var item = s.Pieces(includeArchived: true).FirstOrDefault(p => p.Id == (r.ExcerptId ?? r.ThoughtId));
                string title = item?.BookId is { } b ? s.Book(b)?.Title ?? "" : "미분류";
                return (item?.Text ?? "", title, item?.Page ?? "");
            }).ToList();
        var folded = new Expander
        {
            Header = $"근거 {sourceTexts.Count}개 — 접혀 있습니다. 보지 않고 먼저 써 보세요", IsExpanded = false, Margin = new Thickness(0, 0, 0, 8),
            Content = Ui.Col(sourceTexts.Select(x => (UIElement)Ui.Card(Ui.Col(Ui.Note($"『{x.Item2}』 {(x.Item3.Length > 0 ? x.Item3 + "쪽" : "")}"), Ui.T(x.Item1)), Ui.Shade)).ToArray()),
        };
        stack.Children.Add(folded);

        var kind = Ui.Combo(Kinds, k => k.Label, Kinds.FirstOrDefault(k => k.Key == existing?.Kind));
        var claim = Ui.Box(existing?.Claim ?? "", false, 0, "하나의 주장을 문장으로");
        var body = Ui.Box(existing?.Body ?? "", true, 90, "발췌를 보지 않고 내 말로");
        var principle = Ui.Box(existing?.Principle ?? "", true, 40, "분야 이름을 빼고 쓴 작동 원리 한 문장");
        var limits = Ui.Box(existing?.Limits ?? "", true, 40, "언제 이 주장이 틀리는가 — 충돌 엔진(E3)의 재료입니다");
        var mine = Ui.Box(existing?.RelationToMe ?? "", true, 40, "내 일·삶에서 본 장면");
        stack.Children.Add(Ui.Labeled("종류", kind));
        stack.Children.Add(Ui.Labeled("주장 (필수)", claim));
        stack.Children.Add(Ui.Labeled("내 말로 (필수)", body));
        stack.Children.Add(Ui.Labeled("원리 한 문장", principle, "유추 엔진이 쓰는 1순위 색인입니다. AI 초안은 내가 먼저 써 본 뒤 비교용으로만 봅니다."));
        stack.Children.Add(Ui.Labeled("한계 조건", limits));
        stack.Children.Add(Ui.Labeled("나와의 관계", mine));

        var hint = Ui.Note("");
        int hintIndex = 0;
        var draftPanel = new StackPanel();
        var compare = Ui.BtnAsync("AI 원리 초안과 비교", async () =>
        {
            var svc = host.Services ?? throw new InvalidOperationException("로컬 AI가 꺼져 있습니다.");
            string draft = existing?.PrincipleDraft is { Length: > 0 } d ? d
                : await svc.DraftPrincipleAsync(new Card("", "", claim.Text, body.Text, "", "", "", [], "", ""), CancellationToken.None);
            draftPanel.Children.Clear();
            var row = Ui.Row(Ui.T("AI 초안: " + draft, 13.5, false, Ui.AiInk), Ui.AuthorTag(Author.Ai));
            draftPanel.Children.Add(Ui.Card(row, Ui.AiSoft, Ui.AiSoft));
        });
        compare.IsEnabled = principle.Text.Trim().Length > 0;
        principle.TextChanged += (_, _) => compare.IsEnabled = principle.Text.Trim().Length > 0;
        var hintBtn = Ui.BtnAsync("막혔어요 (질문 받기)", async () =>
        {
            if (hintIndex < Prompts.FixedHints.Length) { hint.Text = "질문: " + Prompts.FixedHints[hintIndex++]; return; }
            var svc = host.Services;
            hint.Text = "질문: " + (svc is null ? Prompts.FixedHints[hintIndex++ % Prompts.FixedHints.Length] : await svc.HintAsync(claim.Text, body.Text, CancellationToken.None));
        });
        stack.Children.Add(Ui.Row(hintBtn, compare));
        stack.Children.Add(hint);
        stack.Children.Add(draftPanel);

        string? saved = null;
        stack.Children.Add(Ui.Row(Ui.Btn("저장", () =>
        {
            string k = Ui.Picked<(string Key, string Label)>(kind).Key ?? "claim";
            if (existing is null)
                saved = s.CreateCard(new(k, claim.Text, body.Text, principle.Text, limits.Text, mine.Text), sources);
            else
            {
                saved = existing.Id;
                if (Rules.Card(claim.Text, body.Text, true) is { } err) throw new RuleException(err);
                string reason = existing.Claim != claim.Text.Trim() || existing.Limits != limits.Text.Trim() ? Ui.Ask(w, "생각의 변화", "무엇 때문에 고쳤나요? (선택)") ?? "" : "";
                s.Db.Tx(() =>
                {
                    s.EditCard(existing.Id, "kind", k);
                    s.EditCard(existing.Id, "claim", claim.Text, reason);
                    s.EditCard(existing.Id, "body", body.Text, reason);
                    s.EditCard(existing.Id, "principle", principle.Text, reason);
                    s.EditCard(existing.Id, "limits", limits.Text, reason);
                    s.EditCard(existing.Id, "relation_to_me", mine.Text, reason);
                });
            }
            host.Touch(saved);
            if (existing is null && sourceTexts.Count > 0) SideBySide(w, body.Text, sourceTexts.Select(x => x.Item1));
            w.DialogResult = true;
        }, true), Ui.Btn("취소", () => w.DialogResult = false)));

        w.Content = Ui.Scroll(stack);
        w.Loaded += (_, _) => claim.Focus();
        return w.ShowDialog() == true ? saved : null;
    }

    /// <summary>다 쓰면 나란히 비교: my words next to the book's.</summary>
    private static void SideBySide(Window owner, string mine, IEnumerable<string> excerpts)
    {
        var w = Ui.Dialog(owner, "나란히 비교", 820);
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                Ui.TwoColumns(Ui.Card(Ui.Col(Ui.T("내 말로", 13, true, Ui.Accent), Ui.T(mine))), Ui.Card(Ui.Col(Ui.T("책에서", 13, true, Ui.Muted), Ui.T(string.Join("\n\n", excerpts)))), 1, 1),
                Ui.Note("빠진 것이나 달리 이해한 것이 보이면 카드를 고치세요."),
                Ui.Btn("닫기", () => w.Close(), true),
            },
        };
        w.ShowDialog();
    }
}

/// <summary>카드: write and read cards; links and neighbours on the right (기획서 8절).</summary>
internal sealed class CardsView(AppHost host, MainWindow main)
{
    public static string? Selected;
    private static string _query = "";
    private Store S => host.Store;

    public UIElement Build()
    {
        var left = new StackPanel();
        left.Children.Add(Ui.H1("카드"));
        var search = Ui.Box(_query, false, 0, "글자 + 의미 검색");
        var list = Ui.List(560);
        async Task Fill()
        {
            _query = search.Text;
            list.Items.Clear();
            var lib = S.Library();
            var recalled = S.RecalledCards(); var verified = S.VerifiedCards();
            var inInsight = S.Insights().SelectMany(i => i.CardIds).ToHashSet();
            var cards = _query.Trim().Length == 0 ? lib.Cards.ToList() : await HybridSearch.SearchCardsAsync(S, host.Services, _query);
            foreach (var c in cards)
            {
                var g = GrowthRules.Of(c, lib.Links, lib.ById, recalled.Contains(c.Id), inInsight.Contains(c.Id), verified.Contains(c.Id));
                list.Items.Add(Ui.Item($"{GrowthRules.Label(g)[..2]} {c.Claim}", c.Id));
            }
            if (list.Items.Count == 0) list.Items.Add(Ui.Item(_query.Length > 0 ? "찾은 카드가 없습니다." : "카드가 없습니다. 담기함이나 등록 화면에서 조각을 카드로 만드세요.", "", Ui.Muted));
        }
        search.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await Fill(); };
        left.Children.Add(Ui.Row(search, Ui.BtnAsync("찾기", Fill)));
        search.Width = 260;
        left.Children.Add(list);
        left.Children.Add(Ui.Btn("새 카드 (근거 없이, 책만 골라서)", NewWithoutSource));
        var detail = new ContentControl();
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: string id } && id.Length > 0) { Selected = id; detail.Content = Detail(id); }
        };
        _ = Fill().ContinueWith(_ =>
        {
            Selected ??= list.Items.OfType<ListBoxItem>().Select(i => i.Tag as string).FirstOrDefault(id => id is { Length: > 0 });
            if (Selected is not null) detail.Content = Detail(Selected);
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return Ui.Scroll(Ui.TwoColumns(left, detail, 2, 3));
    }

    private void NewWithoutSource()
    {
        var books = S.Books();
        if (books.Count == 0) throw new InvalidOperationException("먼저 서재에 책을 등록하세요.");
        var w = Ui.Dialog(main, "어느 책의 카드인가요?", 420);
        var combo = Ui.Combo(books, b => $"『{b.Title}』");
        string? id = null;
        w.Content = new StackPanel { Margin = new Thickness(16), Children = { combo, Ui.Btn("다음", () => { id = Ui.Picked<Book>(combo)!.Id; w.DialogResult = true; }, true) } };
        if (w.ShowDialog() != true) return;
        var card = OpenEditorForBook(id!);
        if (card is not null) { Selected = card; main.Refresh(); }
    }

    private string? OpenEditorForBook(string bookId)
    {
        // a card needs a source: register "from memory" as a thought of that book, then write the card on it
        string? text = Ui.Ask(main, "근거", "이 카드의 근거가 될 생각이나 기억을 한 줄 쓰세요.");
        if (string.IsNullOrWhiteSpace(text)) return null;
        string thought = S.AddThought(bookId, null, PieceKind.Insight, text);
        return CardEditor.Open(host, main, [new Store.SourceRef(null, thought)]);
    }

    private UIElement Detail(string id)
    {
        var c = S.Card(id);
        if (c is null) return Ui.Note("카드를 고르세요.");
        var p = new StackPanel();
        var lib = host.Library();
        var g = GrowthRules.Of(c, lib.Links, lib.ById, S.RecalledCards().Contains(c.Id), S.Insights().Any(i => i.CardIds.Contains(c.Id)), S.VerifiedCards().Contains(c.Id));
        p.Children.Add(Ui.Note(GrowthRules.Label(g) + " · " + string.Join(", ", S.Sources(c.Id).Select(x => $"『{x.BookTitle}』{(x.Page.Length > 0 ? " " + x.Page + "쪽" : "")}").Distinct())));
        p.Children.Add(Ui.Row(Ui.T(c.Claim, 19, true), Ui.AuthorTag(S.AuthorOf("cards", c.Id, "claim") ?? Author.Me)));
        p.Children.Add(Ui.T(c.Body));
        void Field(string label, string field, string text)
        {
            if (text.Length == 0) return;
            p.Children.Add(Ui.Row(Ui.T(label, 13, true, Ui.Muted), Ui.AuthorTag(S.AuthorOf("cards", c.Id, field) ?? Author.Me)));
            p.Children.Add(Ui.T(text));
        }
        Field("원리", "principle", c.Principle);
        Field("한계 조건", "limits", c.Limits);
        Field("나와의 관계", "relation_to_me", c.RelationToMe);
        if (c.Principle.Length == 0 && c.PrincipleDraft.Length > 0)
        {
            p.Children.Add(Ui.Card(Ui.Col(Ui.Row(Ui.T("원리 초안", 13, true, Ui.AiInk), Ui.AuthorTag(Author.Ai)), Ui.T(c.PrincipleDraft, 13.5, false, Ui.AiInk),
                Ui.Note("검색과 유추 후보에는 쓰이지만 내 문장이 아닙니다. 직접 쓰면 그것이 우선합니다."),
                Ui.Btn("초안을 내 원리로 가져오기 (AI 표시 유지)", () => { S.AdoptPrincipleDraft(c.Id); host.Touch(c.Id); main.Refresh(); })), Ui.AiSoft, Ui.AiSoft));
        }
        p.Children.Add(Ui.Row(
            Ui.Btn("고치기", () => { if (CardEditor.Open(host, main, [], c.Id) is not null) main.Refresh(); }, true),
            Ui.Btn("연결 추가", () => AddLink(c)),
            Ui.Btn("실천 만들기", () => AddPractice(c)),
            Ui.Btn("휴지통으로", () => { if (Ui.Confirm("이 카드를 휴지통으로 옮길까요? 통찰의 문장은 남고 출처 자리에 \"삭제된 카드\"가 표시됩니다.")) { S.DeleteCard(c.Id); Selected = null; host.Touch(); main.Refresh(); } })));

        p.Children.Add(Ui.H2("근거"));
        foreach (var src in S.Sources(c.Id)) p.Children.Add(Ui.Card(Ui.Col(Ui.Note($"{PieceKind.Label(src.Kind)} · 『{src.BookTitle}』 {src.Page}"), Ui.T(src.Text)), Ui.Shade));

        p.Children.Add(Ui.H2("연결"));
        var links = lib.Links.Where(l => l.AId == c.Id || l.BId == c.Id).ToList();
        if (links.Count == 0) p.Children.Add(Ui.Note("아직 연결이 없습니다."));
        foreach (var l in links)
        {
            string other = l.AId == c.Id ? l.BId : l.AId;
            var oc = lib.ById.GetValueOrDefault(other);
            var b = Ui.Btn($"{Relation.Label(l.Relation)} · {oc?.Claim ?? "(삭제된 카드)"}", () => { if (oc is not null) { Selected = other; main.Refresh(); } });
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            p.Children.Add(Ui.Col(b, Ui.Note("이유: " + l.Reason + (l.BreaksAt.Length > 0 ? " · 깨지는 곳: " + l.BreaksAt : ""))));
        }

        p.Children.Add(Ui.H2("이웃 (다른 책의 비슷한 카드)"));
        var near = lib.Cards.Where(o => o.Id != c.Id && !Library.SameBook(o, c))
            .Select(o => (o, s: Engines.Similarity(lib, c, Aspect.Body, o, Aspect.Body) ?? 0)).OrderByDescending(x => x.s).Take(4).Where(x => x.s > 0).ToList();
        if (near.Count == 0) p.Children.Add(Ui.Note("없음"));
        foreach (var (o, _) in near)
        {
            var b = Ui.Btn(o.Claim, () => { Selected = o.Id; main.Refresh(); });
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            p.Children.Add(b);
        }

        var revs = S.Revisions(c.Id);
        if (revs.Count > 0)
        {
            p.Children.Add(Ui.H2("생각의 변화"));
            foreach (var r in revs)
                p.Children.Add(Ui.Card(Ui.Col(Ui.Note($"{r.CreatedAt[..10]} · {r.Field}{(r.Reason.Length > 0 ? " · " + r.Reason : "")}"), Ui.T("전: " + r.Old, 13, false, Ui.Muted), Ui.T("후: " + r.New, 13))));
        }
        return p;
    }

    private void AddLink(Card c)
    {
        var w = Ui.Dialog(main, "연결 추가", 640);
        var others = S.Cards().Where(o => o.Id != c.Id).ToList();
        var filter = Ui.Box("", false, 0, "카드 찾기");
        var list = Ui.List(220);
        void Fill()
        {
            list.Items.Clear();
            foreach (var o in others.Where(o => filter.Text.Length == 0 || o.Claim.Contains(filter.Text) || o.Body.Contains(filter.Text)).Take(100))
                list.Items.Add(Ui.Item(o.Claim, o.Id));
        }
        filter.TextChanged += (_, _) => Fill();
        Fill();
        var relation = Ui.Combo(Relation.All, r => $"{Relation.Label(r)} — {Relation.Question(r)}");
        var reason = Ui.Box("", true, 50, "왜 잇나요? (이유 없는 연결은 저장되지 않습니다)");
        var breaks = Ui.Box("", false, 0, "어디서부터 다른가 (선택)");
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children = { Ui.T(c.Claim, 14, true), filter, list, relation, reason, breaks, Ui.Row(Ui.Btn("저장", () =>
            {
                if (list.SelectedItem is not ListBoxItem { Tag: string other }) throw new RuleException("이을 카드를 고르세요.");
                S.AddLink(c.Id, other, Ui.Picked<string>(relation)!, reason.Text, breaks.Text);
                w.DialogResult = true;
            }, true), Ui.Btn("취소", () => w.DialogResult = false)) },
        };
        if (w.ShowDialog() == true) { host.Touch(); main.Refresh(); }
    }

    private void AddPractice(Card c)
    {
        var w = Ui.Dialog(main, "실천 카드", 520);
        var ifBox = Ui.Box("", false, 0, "만약 ~하면");
        var thenBox = Ui.Box("", false, 0, "나는 ~한다");
        var date = new DatePicker { SelectedDate = DateTime.Today.AddDays(7), Margin = new Thickness(0, 2, 0, 8) };
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children = { Ui.T(c.Claim, 14, true), Ui.Labeled("만약", ifBox), Ui.Labeled("나는", thenBox), Ui.Labeled("확인일", date), Ui.Row(Ui.Btn("저장", () =>
            {
                S.AddPractice(c.Id, ifBox.Text, thenBox.Text, date.SelectedDate ?? DateTime.Today.AddDays(7));
                w.DialogResult = true;
            }, true), Ui.Btn("취소", () => w.DialogResult = false)) },
        };
        if (w.ShowDialog() == true) { host.Touch(); main.Refresh(); }
    }
}

/// <summary>서재: shelves and book detail; each book shows the other books it is connected to first, and lonely books are marked.</summary>
internal sealed class LibraryView(AppHost host, MainWindow main)
{
    private static string? _selected;
    private Store S => host.Store;

    public UIElement Build()
    {
        var left = new StackPanel();
        left.Children.Add(Ui.H1("서재"));
        var title = Ui.Box("", false, 0, "제목 (필수)");
        var authors = Ui.Box("", false, 0, "저자");
        var publisher = Ui.Box("", false, 0, "출판사");
        var isbn = Ui.Box("", false, 0, "ISBN (선택)");
        var status = Ui.Combo(BookStatus.All, BookStatus.Label, BookStatus.Reading);
        left.Children.Add(Ui.Card(Ui.Col(Ui.T("책 등록 — 직접 입력", 13, true), title, authors, publisher, isbn, Ui.Row(status, Ui.Btn("등록", () =>
        {
            _selected = S.AddBook(title.Text, authors.Text, Ui.Picked<string>(status)!, isbn.Text, publisher.Text);
            host.Touch();
            main.Refresh();
        }, true)), Ui.Note("도서 검색(국립중앙도서관 등)은 인증키를 받은 뒤 붙입니다. 지금은 직접 입력합니다."))));
        var lib = S.Library();
        var list = Ui.List(420);
        foreach (var st in BookStatus.All)
            foreach (var b in lib.Books.Where(b => b.Status == st))
                list.Items.Add(Ui.Item($"[{BookStatus.Label(b.Status)}] 『{b.Title}』{(lib.LonelyBooks.Contains(b.Id) ? "  · 홀로 있는 책" : "")}{(b.GraduatedAt is not null ? "  · 졸업" : "")}", b.Id));
        left.Children.Add(list);
        var detail = new ContentControl();
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is ListBoxItem { Tag: string id }) { _selected = id; detail.Content = Detail(id); } };
        if (_selected is not null) detail.Content = Detail(_selected);
        return Ui.Scroll(Ui.TwoColumns(left, detail, 2, 3));
    }

    private UIElement Detail(string bookId)
    {
        var b = S.Book(bookId);
        if (b is null) return Ui.Note("책을 고르세요.");
        var lib = S.Library();
        var p = new StackPanel();
        p.Children.Add(Ui.H1($"『{b.Title}』"));
        p.Children.Add(Ui.Note($"{b.Authors} · {b.Publisher} {(b.Isbn13.Length > 0 ? "· ISBN " + b.Isbn13 : "")}"));
        var status = Ui.Combo(BookStatus.All, BookStatus.Label, b.Status);
        status.SelectionChanged += (_, _) => Ui.Guard(() => { S.UpdateBook(b.Id, ("status", Ui.Picked<string>(status))); host.Touch(); });
        p.Children.Add(Ui.Row(status, Ui.Btn("등록 화면", () => EntryWindow.Open(host, main, b.Id), true), Ui.Btn("졸업식", () => Graduate(b)),
            Ui.Btn("제목·저자 고치기", () =>
            {
                if (Ui.Ask(main, "제목", "제목", b.Title) is { } t && Ui.Ask(main, "저자", "저자", b.Authors) is { } a) { S.UpdateBook(b.Id, ("title", t), ("authors", a)); host.Touch(); main.Refresh(); }
            })));
        if (b.ChangedMind.Length > 0) p.Children.Add(Ui.Card(Ui.T("이 책이 바꾼 내 생각: " + b.ChangedMind), Ui.AccentSoft));

        var mine = lib.Cards.Where(c => c.BookIds.Contains(b.Id)).ToList();
        var ids = mine.Select(c => c.Id).ToHashSet();
        var connected = lib.Links.Where(l => ids.Contains(l.AId) ^ ids.Contains(l.BId))
            .SelectMany(l => lib.ById.TryGetValue(ids.Contains(l.AId) ? l.BId : l.AId, out var o) ? o.BookIds : [])
            .Where(x => x != b.Id).GroupBy(x => x).OrderByDescending(g => g.Count()).ToList();
        p.Children.Add(Ui.H2("이어진 다른 책"));
        if (connected.Count == 0) p.Children.Add(Ui.Note(lib.LonelyBooks.Contains(b.Id) ? "아직 홀로 있는 책입니다. 대국이 이 책의 카드를 먼저 부릅니다." : "아직 없습니다."));
        foreach (var g in connected) p.Children.Add(Ui.T($"『{S.Book(g.Key)?.Title}』 — 연결 {g.Count()}개"));

        p.Children.Add(Ui.H2($"이 책의 카드 {mine.Count}장"));
        foreach (var c in mine)
        {
            var btn = Ui.Btn(c.Claim, () => main.OpenCard(c.Id));
            btn.HorizontalContentAlignment = HorizontalAlignment.Left;
            p.Children.Add(btn);
        }
        var pieces = S.Pieces(b.Id, includeArchived: true);
        p.Children.Add(Ui.H2($"담은 조각 {pieces.Count}개"));
        foreach (var x in pieces.TakeLast(30))
            p.Children.Add(Ui.T($"{(x.Kind == PieceKind.Excerpt ? ">" : PieceKind.Label(x.Kind) + ":")} {x.Text}{(x.Page.Length > 0 ? $" (p.{x.Page})" : "")}", 13, false, x.Kind == PieceKind.Excerpt ? Ui.Ink : Ui.Accent));
        return p;
    }

    /// <summary>졸업식: three conditions, shown, never forced.</summary>
    private void Graduate(Book b)
    {
        var w = Ui.Dialog(main, "졸업식", 560);
        var mind = Ui.Box(b.ChangedMind, true, 60, "이 책이 바꾼 내 생각 한 문장");
        var lib = S.Library();
        var g = GraduationRules.Of(b, lib.Cards, lib.Links);
        string Mark(bool ok) => ok ? "✔" : "○";
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                Ui.T($"『{b.Title}』 졸업식", 16, true), Ui.Labeled("① 이 책이 바꾼 내 생각", mind),
                Ui.T($"{Mark(g.HasCard)} ② 지식 카드 1장 이상"), Ui.T($"{Mark(g.HasCrossLink)} ③ 다른 책과의 연결 1개 이상"),
                Ui.Note("연결이 떠오르지 않으면 \"아직 홀로 있는 책\"으로 두고, 대국이 나중에 짝을 찾아 다시 부릅니다."),
                Ui.Row(Ui.Btn("저장", () =>
                {
                    var r = S.Graduate(b.Id, mind.Text);
                    if (b.Status != BookStatus.Done) S.UpdateBook(b.Id, ("status", BookStatus.Done));
                    main.SetStatus(r.Complete ? $"『{b.Title}』 졸업했습니다." : $"『{b.Title}』은 아직 홀로 있는 책으로 둡니다.");
                    w.DialogResult = true;
                }, true), Ui.Btn("취소", () => w.DialogResult = false)),
            },
        };
        if (w.ShowDialog() == true) { host.Touch(); main.Refresh(); }
    }
}

/// <summary>담기함: excerpts and thoughts not yet digested into cards. Items older than 30 days are put away quietly.</summary>
internal sealed class InboxView(AppHost host, MainWindow main)
{
    private static bool _archived;
    private Store S => host.Store;

    public UIElement Build()
    {
        var p = new StackPanel();
        p.Children.Add(Ui.H1("담기함"));
        p.Children.Add(Ui.Note("아직 카드가 되지 않은 조각입니다. 여러 개를 골라(Ctrl/Shift+클릭) 한 장의 카드로 만들 수 있습니다. 30일이 지난 조각은 숙제로 쌓이지 않게 조용히 보관됩니다."));
        var books = S.Books().ToDictionary(b => b.Id);
        var items = S.Pieces(inboxOnly: true, includeArchived: _archived);
        var list = Ui.List(480);
        list.SelectionMode = SelectionMode.Extended;
        foreach (var x in items.AsEnumerable().Reverse())
        {
            string book = x.BookId is { } b && books.TryGetValue(b, out var bk) ? $"『{bk.Title}』" : "미분류";
            list.Items.Add(Ui.Item($"{(x.Kind == PieceKind.Excerpt ? "발췌" : PieceKind.Label(x.Kind))} · {book}{(x.Page.Length > 0 ? " p." + x.Page : "")}\n{x.Text}", x, x.Kind == PieceKind.Excerpt ? Ui.Ink : Ui.Accent));
        }
        if (items.Count == 0) list.Items.Add(Ui.Item("비어 있습니다.", "", Ui.Muted));
        p.Children.Add(Ui.Row(
            Ui.Btn("고른 조각으로 카드 쓰기", () =>
            {
                var chosen = list.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag).OfType<Store.InboxItem>().ToList();
                if (chosen.Count == 0) throw new RuleException("카드로 만들 조각을 고르세요.");
                var refs = chosen.Select(c => c.Table == "excerpts" ? new Store.SourceRef(c.Id, null) : new Store.SourceRef(null, c.Id)).ToList();
                if (CardEditor.Open(host, main, refs) is { } id) { CardsView.Selected = id; main.Refresh(); }
            }, true),
            Ui.BtnAsync("사진에서 글자 읽기 (미분류로)", async () => { await EntryWindow.OcrInto(main, host, null); main.Refresh(); }),
            Ui.Btn("고른 조각을 책에 넣기", () =>
            {
                var chosen = list.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag).OfType<Store.InboxItem>().ToList();
                if (chosen.Count == 0) return;
                var w = Ui.Dialog(main, "어느 책인가요?", 420);
                var combo = Ui.Combo(books.Values, b => $"『{b.Title}』");
                w.Content = new StackPanel { Margin = new Thickness(16), Children = { combo, Ui.Btn("넣기", () => w.DialogResult = true, true) } };
                if (w.ShowDialog() != true || Ui.Picked<Book>(combo) is not { } book) return;
                S.Db.Tx(() => { foreach (var c in chosen) S.Db.Upsert(c.Table, c.Id, ("book_id", book.Id)); });
                host.Touch();
                main.Refresh();
            }),
            Ui.Btn(_archived ? "보관된 것 숨기기" : "보관된 것도 보기", () => { _archived = !_archived; main.Refresh(); })));
        p.Children.Add(list);
        return Ui.Scroll(p);
    }
}
