using System.Windows;
using System.Windows.Controls;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.App;

/// <summary>오늘: 대국 3판 · 떠올리기 · 확인할 실천 · 읽는 책 (기획서 8절). The first screen.</summary>
internal sealed class TodayView(AppHost host, MainWindow main)
{
    private static int _game;
    private Store S => host.Store;

    public UIElement Build()
    {
        var page = new StackPanel();
        page.Children.Add(Ui.H1($"오늘 · {DateTime.Now:M월 d일 dddd}"));
        page.Children.Add(Games());
        page.Children.Add(Recall());
        page.Children.Add(Practices());
        page.Children.Add(Reading());
        return Ui.Scroll(page);
    }

    // ───────────────────────── 연결 대국

    private List<Suggestion> TodayGames()
    {
        var games = S.Today(host.Today);
        if (games.Count > 0) return games;
        var lib = host.Library();
        if (lib.Cards.Count < 2) return [];
        foreach (var p in DailyPicker.Pick(lib, new Random())) S.RecordSuggestion(p, host.Today);
        return S.Today(host.Today);
    }

    private UIElement Games()
    {
        var box = new StackPanel();
        box.Children.Add(Ui.H2("오늘의 대국"));
        var games = TodayGames();
        if (games.Count == 0)
        {
            box.Children.Add(Ui.Card(Ui.Note("짝을 찾을 카드가 아직 적습니다. 서로 다른 책에서 지식 카드를 2장 이상 만들면 대국이 열립니다. 짝이 없으면 억지로 내지 않습니다.")));
            return box;
        }
        _game = Math.Clamp(_game, 0, games.Count - 1);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < games.Count; i++)
        {
            int n = i;
            string mark = games[i].Decided ? (games[i].Adopted ? " ✔" : " ·") : "";
            var b = Ui.Btn($"{i + 1}/{games.Count}{mark}", () => { _game = n; main.Refresh(); }, n == _game);
            tabs.Children.Add(b);
        }
        box.Children.Add(tabs);
        box.Children.Add(Game(games[_game]));
        return box;
    }

    private UIElement CardFace(Card c)
    {
        var src = S.Sources(c.Id);
        string where = src.Count == 0 ? "미분류" : string.Join(", ", src.Select(s => $"『{s.BookTitle}』" + (s.Page.Length > 0 ? $" {s.Page}쪽" : "")).Distinct().Take(2));
        var open = Ui.Btn("카드 열기", () => main.OpenCard(c.Id));
        return Ui.Card(Ui.Col(Ui.Note(where), Ui.T(c.Claim, 16, true), Ui.T(c.Body, 13.5, false, Ui.Muted), open), Ui.Shade);
    }

    private UIElement Game(Suggestion s)
    {
        var a = S.Card(s.AId); var b = S.Card(s.BId);
        if (a is null || b is null) return Ui.Card(Ui.Note("이 대국의 카드가 삭제되었습니다."));
        var panel = new StackPanel();
        panel.Children.Add(Ui.TwoColumns(CardFace(a), CardFace(b)));

        if (s.Decided)
        {
            string outcome = s.Outcome switch { "link" => "연결로 저장", "insight" => "통찰로 저장", "later" => "나중에", _ => "거절: " + RejectReason.Label(s.RejectReason) };
            panel.Children.Add(Ui.Card(Ui.Col(
                Ui.T($"결정: {outcome}", 14, true),
                Ui.T("내가 쓴 공통점: " + (s.MyAnswer.Length > 0 ? s.MyAnswer : "—")),
                Ui.T($"이 짝을 찾은 엔진: {Engine.Label(s.Engine)} ({s.Engine}) — {S.Why(s.Id)}", 13, false, Ui.Muted)), Ui.AccentSoft));
            return panel;
        }

        // ① 내가 먼저
        var answer = Ui.Box(s.MyAnswer, true, 60, "둘의 공통점은 무엇인가요?");
        var hint = Ui.Note("");
        int hintIndex = 0;
        string[] hints = ["두 주장에서 각각 무엇이 원인이고 무엇이 결과인가요?", "두 카드에서 분야 이름을 지우면 무엇이 남나요?", "한쪽의 해법을 다른 쪽에 쓰면 어떻게 될까요?"];
        var step2 = new StackPanel { Visibility = s.AiOpenedAt is null ? Visibility.Collapsed : Visibility.Visible };
        panel.Children.Add(Ui.H2("① 둘의 공통점은 무엇인가요? (내가 먼저)"));
        panel.Children.Add(answer);
        panel.Children.Add(hint);
        panel.Children.Add(Ui.Row(
            Ui.Btn("힌트 질문", () => hint.Text = "힌트: " + hints[hintIndex++ % hints.Length]),
            Ui.Btn("연결점이 없어요", () => Reject(s)),
            Ui.Btn("다음 ▶", () =>
            {
                S.SaveAnswer(s.Id, answer.Text);
                S.OpenAi(s.Id);                                 // refused while empty (P2)
                step2.Visibility = Visibility.Visible;
            }, true)));

        // ② 원리 문장과 (원하면) 로컬 AI의 구조 비교
        step2.Children.Add(Ui.H2("② 두 카드의 원리 문장"));
        step2.Children.Add(Principle(a));
        step2.Children.Add(Principle(b));
        var opinion = new StackPanel();
        step2.Children.Add(Ui.Row(Ui.BtnAsync("로컬 AI 의견 보기", async () =>
        {
            var svc = host.Services ?? throw new InvalidOperationException("로컬 AI가 꺼져 있습니다. 설정에서 켜면 쓸 수 있습니다. 원리 문장만으로도 대국은 진행됩니다.");
            opinion.Children.Clear();
            opinion.Children.Add(Ui.Note("로컬 AI가 두 카드를 비교하는 중입니다 (약 7초)…"));
            var j = await svc.CompareAsync(a, b, CancellationToken.None);
            opinion.Children.Clear();
            opinion.Children.Add(Ui.Card(Ui.Col(
                Ui.T("상대 선수의 의견 — 틀릴 수 있습니다", 12.5, true, Ui.AiInk),
                Ui.T("왼쪽의 구조: " + j.StructureA), Ui.T("오른쪽의 구조: " + j.StructureB), Ui.T("차이: " + j.Difference)), Ui.AiSoft, Ui.AiSoft));
        })));
        step2.Children.Add(opinion);

        // ③ ④ ⑤
        var differs = Ui.Box("", true, 50, "어디까지 같고, 어디서부터 다른가요? (유추가 깨지는 곳)");
        var novelty = Ui.Box("", true, 50, "둘 중 어디에도 없던 새로운 생각은?");
        step2.Children.Add(Ui.H2("③ 어디까지 같고, 어디서부터 다른가?"));
        step2.Children.Add(differs);
        step2.Children.Add(Ui.H2("④ 둘 중 어디에도 없던 새로운 생각은?"));
        step2.Children.Add(novelty);
        step2.Children.Add(Ui.H2("⑤ 저장"));
        var relation = Ui.Combo(Relation.All, r => $"{Relation.Label(r)} — {Relation.Question(r)}", Relation.Analogy);
        step2.Children.Add(Ui.Row(relation, Ui.Btn("연결로 저장", () =>
        {
            S.SaveAnswer(s.Id, answer.Text, differs.Text, novelty.Text);
            S.AddLink(a.Id, b.Id, Ui.Picked<string>(relation)!, answer.Text, differs.Text, s.Engine);
            S.Decide(s.Id, "link");
            host.Touch();
            main.Refresh();
        }, true)));
        var kind = Ui.Combo(InsightKind.All, InsightKind.Label);
        var claim = Ui.Box("", false, 0, "통찰을 한 문장으로");
        step2.Children.Add(Ui.Labeled("통찰 카드 (재료: 이 두 카드, 서로 다른 책 2권 이상)", Ui.Col(claim, Ui.Row(kind, Ui.Btn("통찰로 저장", () =>
        {
            S.SaveAnswer(s.Id, answer.Text, differs.Text, novelty.Text);
            S.CreateInsight(Ui.Picked<string>(kind)!, claim.Text, answer.Text, novelty.Text, [a.Id, b.Id]);
            if (S.Links().All(l => !((l.AId == a.Id && l.BId == b.Id) || (l.AId == b.Id && l.BId == a.Id))) && answer.Text.Trim().Length > 0)
                S.AddLink(a.Id, b.Id, Ui.Picked<string>(relation)!, answer.Text, differs.Text, s.Engine);
            S.Decide(s.Id, "insight");
            host.Touch();
            main.Refresh();
        }, true)))));
        step2.Children.Add(Ui.Row(Ui.Btn("거절", () => Reject(s)), Ui.Btn("나중에", () => { S.SaveAnswer(s.Id, answer.Text); S.Decide(s.Id, "later"); main.Refresh(); })));
        panel.Children.Add(step2);
        return Ui.Card(panel);
    }

    private UIElement Principle(Card c)
    {
        if (c.Principle.Length > 0)
            return Ui.Row(Ui.T("• " + c.Principle), Ui.AuthorTag(S.AuthorOf("cards", c.Id, "principle") ?? Author.Me));
        if (c.PrincipleDraft.Length > 0) return Ui.Row(Ui.T("• " + c.PrincipleDraft), Ui.AuthorTag(Author.Ai));
        return Ui.Note("• (원리 문장 없음) " + Text.Short(c.Claim, 40));
    }

    private void Reject(Suggestion s)
    {
        var w = Ui.Dialog(main, "거절 이유", 360);
        var reason = Ui.Combo(RejectReason.All, RejectReason.Label);
        w.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children = { Ui.T("이유는 다음 짝을 고를 때 반영됩니다."), reason, Ui.Row(Ui.Btn("거절", () =>
            {
                string r = Ui.Picked<string>(reason)!;
                S.Decide(s.Id, r == "later" ? "later" : "reject", r);
                w.DialogResult = true;
            }, true), Ui.Btn("취소", () => w.DialogResult = false)) },
        };
        if (w.ShowDialog() == true) main.Refresh();
    }

    // ───────────────────────── 떠올리기

    private UIElement Recall()
    {
        var box = new StackPanel();
        var due = S.DueRecalls(20);
        box.Children.Add(Ui.H2($"떠올리기 · {due.Count}개"));
        if (due.Count == 0) { box.Children.Add(Ui.Note("오늘 떠올릴 것이 없습니다.")); return box; }
        var item = due[0];
        string prompt;
        UIElement reveal;
        if (item.Entity == "cards" && S.Card(item.EntityId) is { } c)
        {
            var analog = S.Links().FirstOrDefault(l => l.Relation == Relation.Analogy && (l.AId == c.Id || l.BId == c.Id));
            var other = analog is null ? null : S.Card(analog.AId == c.Id ? analog.BId : analog.AId);
            prompt = other is not null && item.State.Reps % 2 == 1 ? Fsrs.LinkPrompt(c, other, analog!.Relation) : Fsrs.PromptFor(c);
            reveal = Ui.Col(Ui.T(c.Claim, 15, true), Ui.T(c.Body), other is null ? Ui.Note("") : Ui.Note("이어진 카드: " + other.Claim));
        }
        else if (item.Entity == "insights" && S.Insights().FirstOrDefault(i => i.Id == item.EntityId) is { } ins)
        {
            prompt = $"\"{Text.Short(ins.Claim, 40)}\" — 이 통찰은 어떤 두 생각에서 나왔고, 무엇이 새로웠나요?";
            reveal = Ui.Col(Ui.T(ins.Claim, 15, true), Ui.T("재료에 없던 것: " + ins.Novelty),
                Ui.Note("재료: " + string.Join(" / ", ins.CardIds.Select(id => S.Card(id)?.Claim ?? "(삭제된 카드)"))));
        }
        else return box;
        var answer = Ui.Box("", true, 50, "보지 않고 떠올려 쓰기");
        var shown = new StackPanel { Visibility = Visibility.Collapsed };
        shown.Children.Add(Ui.Card(reveal, Ui.Shade));
        var grades = Ui.Row(
            Ui.Btn("다시", () => Grade(item.Id, Core.Grade.Again, answer.Text)), Ui.Btn("어려웠음", () => Grade(item.Id, Core.Grade.Hard, answer.Text)),
            Ui.Btn("떠올렸음", () => Grade(item.Id, Core.Grade.Good, answer.Text), true), Ui.Btn("쉬웠음", () => Grade(item.Id, Core.Grade.Easy, answer.Text)));
        shown.Children.Add(grades);
        box.Children.Add(Ui.Card(Ui.Col(Ui.T(prompt, 14.5, true), answer, Ui.Btn("확인", () => shown.Visibility = Visibility.Visible), shown)));
        return box;
    }

    private void Grade(string id, Grade g, string answer)
    {
        S.Review(id, g, answer);
        host.Touch();
        main.Refresh();
    }

    // ───────────────────────── 실천과 회고

    private UIElement Practices()
    {
        var box = new StackPanel();
        var due = S.Practices(dueOnly: true);
        box.Children.Add(Ui.H2($"확인할 실천 · {due.Count}개"));
        foreach (var p in due)
        {
            var card = S.Card(p.EntityId);
            box.Children.Add(Ui.Card(Ui.Col(
                Ui.T($"만약 {p.IfText}, 나는 {p.ThenText}", 14, true),
                Ui.Note($"확인일 {p.CheckOn}" + (card is null ? "" : $" · 카드: {Text.Short(card.Claim, 40)}")),
                Ui.Btn("회고 쓰기", () => Reflect(p, card), true))));
        }
        if (due.Count == 0) box.Children.Add(Ui.Note("확인할 실천이 없습니다. 카드 화면에서 \"만약 ~하면, 나는 ~한다\"를 만들 수 있습니다."));
        return box;
    }

    private void Reflect(Practice p, Card? card)
    {
        var w = Ui.Dialog(main, "회고", 560);
        var result = Ui.Box("", true, 70, "해 보니 어땠나요?");
        var changed = Ui.Box("", true, 50, "무엇이 달라졌나요?");
        var limits = Ui.Box(card?.Limits ?? "", true, 50);
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(Ui.T($"만약 {p.IfText}, 나는 {p.ThenText}", 14, true));
        stack.Children.Add(Ui.Labeled("결과", result));
        stack.Children.Add(Ui.Labeled("달라진 것", changed));
        if (card is not null)
            stack.Children.Add(Ui.Labeled("카드의 한계 조건 고치기", limits, "경험이 앎을 고치는 이 고리가 이 앱이 말하는 지혜입니다. 고치지 않아도 됩니다."));
        stack.Children.Add(Ui.Row(Ui.Btn("저장", () =>
        {
            string? newLimits = card is not null && limits.Text.Trim() != card.Limits ? limits.Text : null;
            S.Reflect(p.Id, result.Text, changed.Text, newLimits);
            w.DialogResult = true;
        }, true), Ui.Btn("취소", () => w.DialogResult = false)));
        w.Content = stack;
        if (w.ShowDialog() == true) { host.Touch(card?.Id); main.Refresh(); }
    }

    // ───────────────────────── 읽는 책

    private UIElement Reading()
    {
        var box = new StackPanel();
        var books = S.Books();
        var reading = books.Where(b => b.Status == BookStatus.Reading).ToList();
        box.Children.Add(Ui.H2("읽는 책"));
        foreach (var b in reading)
            box.Children.Add(Ui.Row(Ui.T($"『{b.Title}』 {b.Authors}", 14), Ui.Btn("등록", () => EntryWindow.Open(host, main, b.Id))));
        if (reading.Count == 0) box.Children.Add(Ui.Note("읽는 중인 책이 없습니다. 서재에서 책을 등록하세요."));
        var lonely = host.Store.Library().LonelyBooks;
        var alone = books.Where(b => lonely.Contains(b.Id)).ToList();
        if (alone.Count > 0)
        {
            box.Children.Add(Ui.H2("아직 홀로 있는 책"));
            box.Children.Add(Ui.Note("다 읽었지만 다른 책과 이어진 카드가 없습니다. 대국이 이 책의 카드를 먼저 부릅니다."));
            foreach (var b in alone) box.Children.Add(Ui.T($"『{b.Title}』"));
        }
        return box;
    }
}
