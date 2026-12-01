using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KnowlBook.Ai;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.App;

/// <summary>지도: one card in the middle, neighbours up to two steps only (D8), and the book × book table of links.</summary>
internal sealed class MapView(AppHost host, MainWindow main)
{
    private static string? _center;
    private Store S => host.Store;

    public UIElement Build()
    {
        var lib = S.Library();
        var p = new StackPanel();
        p.Children.Add(Ui.H1("지도"));
        if (lib.Cards.Count == 0) { p.Children.Add(Ui.Note("카드가 없습니다.")); return Ui.Scroll(p); }
        _center ??= CardsView.Selected ?? lib.Links.SelectMany(l => new[] { l.AId, l.BId }).GroupBy(x => x).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? lib.Cards[0].Id;
        if (!lib.ById.ContainsKey(_center)) _center = lib.Cards[0].Id;
        var picker = Ui.Combo(lib.Cards, c => Text.Short(c.Claim, 60), lib.ById[_center]);
        picker.Width = 520;
        picker.SelectionChanged += (_, _) => { _center = Ui.Picked<Card>(picker)?.Id; main.Refresh(); };
        p.Children.Add(Ui.Row(Ui.T("가운데 카드: ", 13, true), picker));
        p.Children.Add(Graph(lib, _center));
        p.Children.Add(Ui.H2("책 × 책 연결"));
        p.Children.Add(BookTable(lib));
        return Ui.Scroll(p);
    }

    private UIElement Graph(Library lib, string center)
    {
        const double W = 900, H = 560, cx = W / 2, cy = H / 2;
        var canvas = new Canvas { Width = W, Height = H, Background = Ui.Shade, Margin = new Thickness(0, 8, 0, 8), ClipToBounds = true };
        var adj = lib.Links.SelectMany(l => new[] { (l.AId, l.BId, l), (l.BId, l.AId, l) }).GroupBy(x => x.Item1).ToDictionary(g => g.Key, g => g.Select(x => (Other: x.Item2, Link: x.l)).ToList());
        var ring1 = adj.GetValueOrDefault(center)?.Select(x => x.Other).Distinct().Where(lib.ById.ContainsKey).ToList() ?? [];
        var ring2 = ring1.SelectMany(r => adj.GetValueOrDefault(r)?.Select(x => x.Other) ?? []).Distinct().Where(x => x != center && !ring1.Contains(x) && lib.ById.ContainsKey(x)).Take(24).ToList();
        var pos = new Dictionary<string, Point> { [center] = new(cx, cy) };
        for (int i = 0; i < ring1.Count; i++) { double a = 2 * Math.PI * i / Math.Max(1, ring1.Count); pos[ring1[i]] = new(cx + 255 * Math.Cos(a), cy + 150 * Math.Sin(a)); }
        for (int i = 0; i < ring2.Count; i++) { double a = 2 * Math.PI * (i + 0.5) / Math.Max(1, ring2.Count); pos[ring2[i]] = new(cx + 360 * Math.Cos(a), cy + 235 * Math.Sin(a)); }
        foreach (var l in lib.Links.Where(l => pos.ContainsKey(l.AId) && pos.ContainsKey(l.BId)))
        {
            var (a, b) = (pos[l.AId], pos[l.BId]);
            canvas.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = b.X, Y2 = b.Y, Stroke = l.Relation == Relation.Tension ? Ui.Warn : Ui.Line, StrokeThickness = l.Relation == Relation.Analogy ? 2.5 : 1.5 });
            var label = new TextBlock { Text = Relation.Label(l.Relation), FontSize = 10.5, Foreground = Ui.Muted };
            Canvas.SetLeft(label, (a.X + b.X) / 2); Canvas.SetTop(label, (a.Y + b.Y) / 2);
            canvas.Children.Add(label);
        }
        foreach (var (id, pt) in pos)
        {
            var c = lib.ById[id];
            var book = c.BookIds.FirstOrDefault() is { } bid ? lib.Books.FirstOrDefault(b => b.Id == bid)?.Title ?? "" : "미분류";
            var node = new Border
            {
                Width = id == center ? 210 : 160, Background = id == center ? Ui.AccentSoft : Ui.Paper, BorderBrush = id == center ? Ui.Accent : Ui.Line,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 4, 6, 4), Cursor = System.Windows.Input.Cursors.Hand,
                Child = Ui.Col(new TextBlock { Text = Text.Short(c.Claim, 46), TextWrapping = TextWrapping.Wrap, FontSize = 11.5 }, new TextBlock { Text = "『" + Text.Short(book, 14) + "』", FontSize = 10, Foreground = Ui.Muted }),
            };
            node.MouseLeftButtonUp += (_, _) => { if (id == center) main.OpenCard(id); else { _center = id; main.Refresh(); } };
            Canvas.SetLeft(node, pt.X - node.Width / 2); Canvas.SetTop(node, pt.Y - 22);
            canvas.Children.Add(node);
        }
        if (ring1.Count == 0) { var t = Ui.Note("이 카드는 아직 연결이 없습니다."); Canvas.SetLeft(t, 20); Canvas.SetTop(t, 20); canvas.Children.Add(t); }
        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 560, HorizontalAlignment = HorizontalAlignment.Left };
    }

    private static UIElement BookTable(Library lib)
    {
        var books = lib.Books.Where(b => lib.Cards.Any(c => c.BookIds.Contains(b.Id))).Take(14).ToList();
        if (books.Count < 2) return Ui.Note("카드가 있는 책이 두 권 이상이면 보입니다.");
        var count = new Dictionary<(string, string), int>();
        foreach (var l in lib.Links)
        {
            if (!lib.ById.TryGetValue(l.AId, out var a) || !lib.ById.TryGetValue(l.BId, out var b)) continue;
            foreach (var x in a.BookIds) foreach (var y in b.BookIds) if (x != y) { count[(x, y)] = count.GetValueOrDefault((x, y)) + 1; count[(y, x)] = count.GetValueOrDefault((y, x)) + 1; }
        }
        var g = new Grid { Margin = new Thickness(0, 4, 0, 8) };
        for (int i = 0; i <= books.Count; i++) { g.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 0 ? new GridLength(170) : new GridLength(70) }); g.RowDefinitions.Add(new RowDefinition()); }
        void Cell(int r, int c, string text, Brush? bg = null)
        {
            var b = new Border { BorderBrush = Ui.Line, BorderThickness = new Thickness(0.5), Background = bg ?? Ui.Paper, Padding = new Thickness(4), Child = new TextBlock { Text = text, FontSize = 11.5, TextWrapping = TextWrapping.Wrap } };
            Grid.SetRow(b, r); Grid.SetColumn(b, c); g.Children.Add(b);
        }
        for (int i = 0; i < books.Count; i++) { Cell(0, i + 1, Text.Short(books[i].Title, 10), Ui.Shade); Cell(i + 1, 0, Text.Short(books[i].Title, 18), Ui.Shade); }
        for (int r = 0; r < books.Count; r++)
            for (int c = 0; c < books.Count; c++)
            {
                int n = r == c ? 0 : count.GetValueOrDefault((books[r].Id, books[c].Id)) / 2;
                Cell(r + 1, c + 1, r == c ? "—" : n == 0 ? "" : n.ToString(), n > 0 ? Ui.AccentSoft : null);
            }
        return g;
    }
}

/// <summary>화두: up to twelve big questions; new cards are checked against them (E5).</summary>
internal sealed class QuestionsView(AppHost host, MainWindow main)
{
    private Store S => host.Store;

    public UIElement Build()
    {
        var p = new StackPanel();
        p.Children.Add(Ui.H1("화두"));
        p.Children.Add(Ui.Note($"늘 품고 있는 큰 질문 {QuestionEngine.MaxActive}개까지. 카드가 들어올 때마다 대조해 답이 될 만한 카드를 모읍니다. 맞는지는 내가 표시합니다."));
        var box = Ui.Box("", false, 0, "새 화두");
        box.Width = 520;
        p.Children.Add(Ui.Row(box, Ui.Btn("추가", () => { S.AddQuestion(box.Text); host.Touch(); main.Refresh(); }, true)));
        var questions = S.Questions();
        p.Children.Add(Ui.BtnAsync("모든 화두를 카드와 다시 대조", async () => { await Match(questions); main.Refresh(); }));
        foreach (var q in questions)
        {
            var inner = new StackPanel();
            inner.Children.Add(Ui.Row(Ui.T(q.Text, 15, true, q.Active ? Ui.Ink : Ui.Muted),
                Ui.Btn(q.Active ? "내려놓기" : "다시 품기", () => { S.SetQuestionActive(q.Id, !q.Active); main.Refresh(); })));
            foreach (var (cardId, score, verdict) in S.QuestionHits(q.Id).Take(8))
            {
                var c = S.Card(cardId);
                if (c is null) continue;
                var open = Ui.Btn(Text.Short(c.Claim, 70), () => main.OpenCard(c.Id));
                open.HorizontalContentAlignment = HorizontalAlignment.Left;
                inner.Children.Add(Ui.Row(open,
                    Ui.Btn(verdict == "yes" ? "✔ 답이 됨" : "답이 됨", () => { S.JudgeQuestionHit(q.Id, cardId, "yes"); main.Refresh(); }),
                    Ui.Btn(verdict == "no" ? "✖ 아님" : "아님", () => { S.JudgeQuestionHit(q.Id, cardId, "no"); main.Refresh(); })));
            }
            p.Children.Add(Ui.Card(inner));
        }
        if (questions.Count == 0) p.Children.Add(Ui.Note("아직 화두가 없습니다. 예: \"작은 실패는 언제 약이 되는가?\""));
        return Ui.Scroll(p);
    }

    private async Task Match(IReadOnlyList<Store.Question> questions)
    {
        var lib = host.Library();
        var svc = host.Services;
        foreach (var q in questions.Where(q => q.Active))
        {
            float[]? qv = null;
            if (svc is not null) { try { qv = await svc.EmbedTextAsync(q.Text, CancellationToken.None); } catch (AiException) { } }
            foreach (var (cardId, score) in QuestionEngine.Hits(q.Text, qv, lib)) S.RecordQuestionHit(q.Id, cardId, score);
        }
    }
}

/// <summary>나의 책: chapters written from insights, the rule-based editor, exports; and the weekly issues.</summary>
internal sealed class MyBookView(AppHost host, MainWindow main)
{
    private static string? _chapter;
    private Store S => host.Store;

    public UIElement Build()
    {
        var p = new StackPanel();
        p.Children.Add(Ui.H1("나의 책"));
        var lib = S.Library();
        var insights = S.Insights();
        var chapters = S.Chapters();
        var placed = chapters.SelectMany(c => c.Items).Where(i => i.EntityKind == "insight").Select(i => i.EntityId).ToHashSet();
        foreach (var group in Editor.ChapterCandidates(insights, lib, placed).Take(3))
        {
            p.Children.Add(Ui.Card(Ui.Col(Ui.T("이 장을 쓸 때가 되었습니다", 15, true, Ui.Accent),
                Ui.Note($"통찰 {group.Count}장이 서로 다른 책 3권 이상에서 모였습니다: " + string.Join(" / ", group.Select(i => Text.Short(i.Claim, 30)))),
                Ui.Btn("이 통찰들로 장 만들기", () =>
                {
                    if (Ui.Ask(main, "장 제목", "장 제목과 흐름은 내가 정합니다. 제목은?") is { Length: > 0 } t)
                    { _chapter = S.AddChapter(t, group.Select(i => ("insight", i.Id))); host.Touch(); main.Refresh(); }
                }, true)), Ui.AccentSoft));
        }

        var left = new StackPanel();
        left.Children.Add(Ui.H2("장"));
        foreach (var ch in chapters)
            left.Children.Add(Ui.Btn($"{ch.Position + 1}. {ch.Title}{(ch.Locked ? " 🔒" : "")}", () => { _chapter = ch.Id; main.Refresh(); }, ch.Id == _chapter));
        left.Children.Add(Ui.Btn("+ 빈 장", () => { if (Ui.Ask(main, "장 제목", "제목") is { Length: > 0 } t) { _chapter = S.AddChapter(t, []); host.Touch(); main.Refresh(); } }));
        left.Children.Add(Ui.H2($"통찰 {insights.Count}장"));
        foreach (var i in insights.Take(40))
        {
            var row = Ui.Col(Ui.T(i.Claim, 13.5, true), Ui.Note($"{InsightKind.Label(i.Kind)} · 새로운 것: {i.Novelty}" + (i.CardIds.Any(id => S.Card(id) is null) ? " · (삭제된 카드 포함)" : "")));
            if (_chapter is not null) row.Children.Add(Ui.Btn("이 장에 넣기", () => { S.AddChapterItem(_chapter, "insight", i.Id); host.Touch(); main.Refresh(); }));
            left.Children.Add(Ui.Card(row));
        }

        var right = _chapter is not null && chapters.FirstOrDefault(c => c.Id == _chapter) is { } cur ? ChapterEditor(cur, lib, insights) : Ui.Note("장을 고르거나 만드세요.");
        p.Children.Add(Ui.TwoColumns(left, right, 2, 3));
        p.Children.Add(Issues(lib, insights));
        return Ui.Scroll(p);
    }

    private UIElement ChapterEditor(Chapter ch, Library lib, IReadOnlyList<Insight> insights)
    {
        var p = new StackPanel();
        var title = Ui.Box(ch.Title);
        var body = Ui.Box(ch.Body, true, 340, "문단은 빈 줄로 나눕니다. 오른쪽 재료의 [인용]을 누르면 [[card:…]] 표시가 들어가고, 내보낼 때 책·쪽수 주석이 됩니다.");
        title.IsReadOnly = body.IsReadOnly = ch.Locked;
        p.Children.Add(Ui.H2("장 쓰기" + (ch.Locked ? " (잠김)" : "")));
        p.Children.Add(title);
        p.Children.Add(body);
        p.Children.Add(Ui.Row(
            Ui.Btn("저장", () => { S.SaveChapter(ch.Id, title.Text, ch.Outline, body.Text); host.Touch(); main.Refresh(); }, true),
            Ui.Btn(ch.Locked ? "잠금 풀기" : "잠그기", () => { if (!ch.Locked) S.SaveChapter(ch.Id, title.Text, ch.Outline, body.Text); S.LockChapter(ch.Id, !ch.Locked); main.Refresh(); }),
            Ui.Btn("Markdown 내보내기", () => Export(ch, "md")), Ui.Btn("DOCX 내보내기", () => Export(ch, "docx"))));

        var notes = Editor.Review(ch with { Body = body.Text }, lib, insights);
        p.Children.Add(Ui.H2("편집자 의견 (규칙으로 점검)"));
        if (notes.Count == 0) p.Children.Add(Ui.Note("지적할 것이 없습니다."));
        foreach (var n in notes) p.Children.Add(Ui.Card(Ui.T(n, 13.5), Ui.WarnSoft, Ui.WarnSoft));

        p.Children.Add(Ui.H2("이 장의 재료"));
        foreach (var item in ch.Items)
        {
            string label = item.EntityKind == "insight" ? insights.FirstOrDefault(i => i.Id == item.EntityId)?.Claim ?? "(삭제된 통찰)" : lib.ById.GetValueOrDefault(item.EntityId)?.Claim ?? "(삭제된 카드)";
            p.Children.Add(Ui.Row(Ui.T((item.EntityKind == "insight" ? "통찰 · " : "카드 · ") + Text.Short(label, 60), 13), Ui.Btn("인용", () =>
            {
                if (ch.Locked) return;
                int at = body.CaretIndex;
                body.Text = body.Text.Insert(at, " " + Citations.Tag(item.EntityKind, item.EntityId));
                body.CaretIndex = at;
            })));
            if (item.EntityKind == "insight" && insights.FirstOrDefault(i => i.Id == item.EntityId) is { } ins)
                foreach (var cid in ins.CardIds)
                    if (lib.ById.TryGetValue(cid, out var c))
                        p.Children.Add(Ui.Row(Ui.Note("    카드 · " + Text.Short(c.Claim, 56)), Ui.Btn("인용", () =>
                        {
                            if (ch.Locked) return;
                            int at = body.CaretIndex;
                            body.Text = body.Text.Insert(at, " " + Citations.Tag("card", cid));
                        })));
        }
        return p;
    }

    private void Export(Chapter ch, string ext)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = ch.Title + "." + ext, Filter = ext == "md" ? "Markdown|*.md" : "Word 문서|*.docx" };
        if (dlg.ShowDialog(main) != true) return;
        var m = ChapterExport.Build(S.Chapters().First(c => c.Id == ch.Id), S);
        if (ext == "md") File.WriteAllText(dlg.FileName, ChapterExport.Markdown(m), new System.Text.UTF8Encoding(false));
        else ChapterExport.Docx(m, dlg.FileName);
        main.SetStatus($"내보냈습니다: {dlg.FileName} (주 {m.Notes.Count}개, 참고문헌 {m.Bibliography.Count}권)");
    }

    private UIElement Issues(Library lib, IReadOnlyList<Insight> insights)
    {
        var p = new StackPanel();
        p.Children.Add(Ui.H2("주간호"));
        var week = WeeklyIssue.WeekStart(DateTime.Now);
        var note = Ui.Box("", true, 60, "이번 주의 생각 (선택)");
        var preview = Ui.T(WeeklyIssue.Build(week, lib, insights), 13);
        p.Children.Add(Ui.Card(Ui.Col(preview, note, Ui.Btn("이번 주 호 저장", () =>
        {
            S.SaveIssue(week, WeeklyIssue.Build(week, lib, insights, note.Text), note.Text);
            host.Touch();
            main.Refresh();
        }, true)), Ui.Shade));
        foreach (var (start, body) in S.Issues().Take(8))
            p.Children.Add(new Expander { Header = $"{start} 주", Content = Ui.T(body, 13), Margin = new Thickness(0, 2, 0, 2) });
        return p;
    }
}

/// <summary>지표 (기획서 10절): recomputed from the raw tables every time; engines are compared with chance (E6).</summary>
internal sealed class MetricsView(AppHost host)
{
    public UIElement Build()
    {
        var m = host.Store.Metrics();
        var p = new StackPanel();
        p.Children.Add(Ui.H1("지표"));
        p.Children.Add(Ui.Note("목표값은 근거 있는 기준치가 아니라 출발 가설입니다. 카드 수·책 권수는 목표로 삼지 않습니다."));
        var rows = new (string Name, string Value, string Goal)[]
        {
            ("월간 살아 있는 통찰 (북극성)", m.LivingInsights.ToString(), "—"),
            ("교차 책 연결률", Ui.Pct(m.CrossBookLinkRate), "50% 이상"),
            ("홀로 있는 책", Ui.Pct(m.LonelyBookRate), "20% 이하"),
            ("소화율", Ui.Pct(m.DigestRate), "30% 이상"),
            ("엔진 우위 (E1~E5 ÷ E6)", m.EngineAdvantage is { } a ? $"{a:0.0}배" : "아직 모름", "2배 이상"),
            ("내 문장 비율 (통찰)", Ui.Pct(m.MyInsightRate), "80% 이상"),
            ("지혜 고리 (이번 달)", m.WisdomLoopsThisMonth + "장", "월 2장 이상"),
            ("대국 지속 (주 4일 이상인 주)", m.GameWeeksRate is { } g ? Ui.Pct(g) : "아직 모름", "70% 이상"),
        };
        var grid = new Grid { Margin = new Thickness(0, 8, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        for (int i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition());
            var (n, v, goal) = rows[i];
            foreach (var (text, col, bold) in new[] { (n, 0, false), (v, 1, true), (goal, 2, false) })
            {
                var t = Ui.T(text, 14, bold, col == 2 ? Ui.Muted : Ui.Ink);
                Grid.SetRow(t, i); Grid.SetColumn(t, col);
                grid.Children.Add(t);
            }
        }
        p.Children.Add(grid);
        p.Children.Add(Ui.H2("엔진별 채택률"));
        p.Children.Add(Ui.Note("첫 4주는 엔진을 같은 비중으로 돌려 측정하고, 이후 채택률에 따라 비중을 조정합니다. 우연(E6)은 늘 15% 이상 섞입니다."));
        foreach (var (e, (adopted, decided)) in m.Engines)
            p.Children.Add(Ui.T($"{e} {Engine.Label(e)}: {adopted}/{decided} 채택" + (decided > 0 ? $" ({adopted * 100 / decided}%)" : ""), 14));
        return Ui.Scroll(p);
    }
}

/// <summary>설정: AI (this PC only), data folder, backup, Markdown copy, photo folder, privacy.</summary>
internal sealed class SettingsView(AppHost host, MainWindow main)
{
    public UIElement Build()
    {
        var p = new StackPanel();
        p.Children.Add(Ui.H1("설정"));
        var s = host.AiSettings;
        p.Children.Add(Ui.H2("로컬 AI"));
        p.Children.Add(Ui.Note("AI는 이 컴퓨터의 Ollama만 씁니다. 주소는 127.0.0.1·localhost만 허용되며 카드 내용은 PC 밖으로 나가지 않습니다. 꺼도 등록·카드·연결·대국·떠올리기는 모두 동작합니다."));
        var enabled = new CheckBox { Content = "로컬 AI 사용", IsChecked = s.Enabled, Margin = new Thickness(0, 4, 0, 4), FontSize = 14 };
        var endpoint = Ui.Box(s.Endpoint);
        var model = new ComboBox { IsEditable = true, Text = s.Model, FontSize = 13.5, Margin = new Thickness(0, 2, 0, 6) };
        foreach (var m in new[] { AiSettings.DefaultModel, AiSettings.AlternativeModel }) model.Items.Add(m);
        var embed = new ComboBox { IsEditable = true, Text = s.EmbedModel, FontSize = 13.5, Margin = new Thickness(0, 2, 0, 6) };
        embed.Items.Add(AiSettings.DefaultEmbed);
        var result = Ui.Note("");
        p.Children.Add(enabled);
        p.Children.Add(Ui.Labeled("주소", endpoint));
        p.Children.Add(Ui.Labeled("모델", model, $"기본 {AiSettings.DefaultModel}. 대안 {AiSettings.AlternativeModel}은 더 정확했지만 짝당 약 18초로 느립니다(M0 결과)."));
        p.Children.Add(Ui.Labeled("임베딩 모델", embed));
        p.Children.Add(Ui.Row(Ui.Btn("저장", () =>
        {
            if (!EndpointPolicy.TryParse(endpoint.Text, out _, out var err)) throw new InvalidOperationException(err);
            new AiSettings(enabled.IsChecked == true, endpoint.Text, model.Text, embed.Text, s.TimeoutSeconds).Save(host.Db);
            host.ResetAi();
            host.Worker.Scan();
            host.Kick();
            result.Text = "저장했습니다.";
        }, true), Ui.BtnAsync("연결 시험", async () =>
        {
            if (!EndpointPolicy.TryParse(endpoint.Text, out _, out var err)) { result.Text = err!; return; }
            using var c = new OllamaClient(new AiSettings(true, endpoint.Text, model.Text, embed.Text, 15));
            var models = await c.ListModelsAsync(CancellationToken.None);
            foreach (var m in models.Where(m => !model.Items.Contains(m))) model.Items.Add(m);
            result.Text = $"연결되었습니다. 설치된 모델 {models.Count}개" +
                (models.Any(m => m.StartsWith(model.Text, StringComparison.OrdinalIgnoreCase)) ? "" : $" — '{model.Text}'은 없습니다. 'ollama pull {model.Text}'로 받으세요.") +
                (models.Any(m => m.StartsWith(embed.Text, StringComparison.OrdinalIgnoreCase)) ? "" : $" — 임베딩 '{embed.Text}'이 없습니다.");
        })));
        p.Children.Add(result);
        p.Children.Add(Ui.Note($"AI 준비 대기열: {host.Worker.Pending}건 (새 카드·고친 카드의 임베딩과 원리 초안)"));

        p.Children.Add(Ui.H2("도서 검색"));
        p.Children.Add(Ui.Note("책을 등록할 때 제목으로 찾아 표지와 정보를 한 번에 불러옵니다. 보내지는 것은 검색어뿐입니다. 키는 이 Windows 계정에서만 풀리게 암호화해 저장합니다."));
        p.Children.Add(Ui.Note("카카오: developers.kakao.com에서 앱을 만들고 [REST API 키]. 네이버: developers.naver.com에서 애플리케이션 등록 후 [검색] API의 Client ID·Secret. Google Books는 키 없이도 되지만 자주 한도에 걸립니다."));
        var provider = Ui.Combo(BookSearchSettings.Providers, x => x.Label, BookSearchSettings.Providers.First(x => x.Key == BookSearchSettings.Provider(host)));
        PasswordBox Pw(string key) => new() { Password = BookSearchSettings.Secret(host, key), FontSize = 13.5, Margin = new Thickness(0, 2, 0, 6), Width = 420, HorizontalAlignment = HorizontalAlignment.Left };
        var kakao = Pw("books.kakao_key"); var naverId = Pw("books.naver_id"); var naverSecret = Pw("books.naver_secret"); var google = Pw("books.google_key");
        var bookResult = Ui.Note("");
        p.Children.Add(Ui.Labeled("쓸 서비스", provider));
        p.Children.Add(Ui.Labeled("카카오 REST API 키", kakao));
        p.Children.Add(Ui.Labeled("네이버 Client ID", naverId));
        p.Children.Add(Ui.Labeled("네이버 Client Secret", naverSecret));
        p.Children.Add(Ui.Labeled("Google Books API 키 (선택)", google));
        void SaveBooks()
        {
            host.Db.SetMeta("books.provider", Ui.Picked<(string Key, string Label)>(provider).Key);
            BookSearchSettings.SetSecret(host, "books.kakao_key", kakao.Password);
            BookSearchSettings.SetSecret(host, "books.naver_id", naverId.Password);
            BookSearchSettings.SetSecret(host, "books.naver_secret", naverSecret.Password);
            BookSearchSettings.SetSecret(host, "books.google_key", google.Password);
        }
        p.Children.Add(Ui.Row(Ui.Btn("저장", () => { SaveBooks(); bookResult.Text = "저장했습니다. " + BookSearchSettings.Describe(host); }, true),
            Ui.BtnAsync("시험 검색 (\"어텐션\")", async () =>
            {
                SaveBooks();
                var search = BookSearchSettings.Create(host);
                try
                {
                    var hits = await search.SearchAsync("어텐션", CancellationToken.None);
                    bookResult.Text = $"{search.Name}: {hits.Count}권 — " + string.Join(" / ", hits.Take(3).Select(h => h.Title + (h.CoverUrl.Length > 0 ? " (표지 있음)" : "")));
                }
                catch (Books.BookSearchException ex) { bookResult.Text = ex.Message; }
                finally { (search as IDisposable)?.Dispose(); }
            })));
        p.Children.Add(bookResult);

        p.Children.Add(Ui.H2("자료"));
        p.Children.Add(Ui.T("자료 폴더: " + host.Home, 13.5));
        p.Children.Add(Ui.Note("원본은 SQLite(knowlbook.db)이고, 읽을 수 있는 Markdown 사본이 markdown 폴더에 자동으로 만들어집니다. 사본만으로도 내용을 되살릴 수 있습니다."));
        p.Children.Add(Ui.Row(
            Ui.Btn("자료 폴더 열기", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(host.Home) { UseShellExecute = true })),
            Ui.Btn("지금 백업", () => main.SetStatus("백업했습니다: " + host.Db.Backup(host.BackupDir))),
            Ui.Btn("Markdown 사본 지금 쓰기", () => main.SetStatus($"Markdown 사본 파일 {host.WriteCopy()}개를 썼습니다: {host.CopyDir}")),
            Ui.Btn("Markdown 사본에서 되살리기", Restore)));
        if (host.Store.Books().Count == 0)
            p.Children.Add(Ui.Btn("예제 서재 넣기 (빈 서재에서만)", () => { Data.SampleLibrary.Seed(host.Store); host.Touch(); main.Go("today"); }));

        p.Children.Add(Ui.H2("사진 폴더 감시"));
        var folder = Ui.Box(host.Db.Meta("photo.folder") ?? "", false, 0, "예: 휴대폰 사진이 동기화되는 폴더");
        p.Children.Add(Ui.Note("이 폴더에 새 사진이 들어오면 Windows 글자 인식으로 읽어 담기함(미분류)에 넣습니다. 사진은 보관하지 않습니다."));
        p.Children.Add(Ui.Row(folder, Ui.Btn("저장", () =>
        {
            string dir = folder.Text.Trim();
            if (dir.Length > 0 && !Directory.Exists(dir)) throw new InvalidOperationException("폴더가 없습니다.");
            host.Db.SetMeta("photo.folder", dir);
            PhotoWatcher.Start(host, main);
            main.SetStatus(dir.Length > 0 ? "사진 폴더를 감시합니다: " + dir : "사진 폴더 감시를 껐습니다.");
        })));
        folder.Width = 520;

        p.Children.Add(Ui.H2("내용 잠금"));
        p.Children.Add(Ui.Note("비밀번호를 정하면 앱을 열 때와 [잠그기]를 누를 때 화면을 가립니다. DB 파일을 암호화하지는 않습니다."));
        bool locked = !string.IsNullOrEmpty(host.Db.Meta("lock.hash"));
        p.Children.Add(Ui.Row(Ui.Btn(locked ? "비밀번호 바꾸기" : "비밀번호 정하기", () =>
        {
            var w = Ui.Dialog(main, "내용 잠금 비밀번호", 380);
            var a = new PasswordBox { FontSize = 14, Margin = new Thickness(0, 4, 0, 6) };
            var b = new PasswordBox { FontSize = 14, Margin = new Thickness(0, 4, 0, 8) };
            w.Content = new StackPanel { Margin = new Thickness(16), Children = { Ui.T("새 비밀번호"), a, Ui.T("한 번 더"), b, Ui.Btn("저장", () =>
            {
                if (Core.ContentLock.Validate(a.Password) is { } err) throw new InvalidOperationException(err);
                if (a.Password != b.Password) throw new InvalidOperationException("두 비밀번호가 다릅니다.");
                host.Db.SetMeta("lock.hash", Core.ContentLock.Hash(a.Password));
                w.DialogResult = true;
            }, true) } };
            if (w.ShowDialog() == true) { main.SetStatus("내용 잠금을 켰습니다."); main.Refresh(); }
        }), locked ? Ui.Btn("잠금 끄기", () =>
        {
            if (Ui.Ask(main, "잠금 끄기", "지금 비밀번호") is { } pw && Core.ContentLock.Verify(pw, host.Db.Meta("lock.hash")))
            { host.Db.SetMeta("lock.hash", null); main.SetStatus("내용 잠금을 껐습니다."); main.Refresh(); }
            else throw new InvalidOperationException("비밀번호가 맞지 않습니다.");
        }) : Ui.Note("")));

        p.Children.Add(Ui.H2("단축키"));
        p.Children.Add(Ui.T("Ctrl+Shift+K  어디서나 빠른 담기", 13.5));
        p.Children.Add(Ui.T("등록 화면: Enter 다음 조각 · Shift+Enter 줄바꿈 · Ctrl+Enter 이 조각을 카드로", 13.5));

        p.Children.Add(Ui.H2("개인정보"));
        p.Children.Add(Ui.Note("계정·서버·사용 기록 수집이 없습니다. 외부 AI로 보내는 기능도 없습니다. 모든 자료는 이 PC의 자료 폴더에만 있습니다. 밖으로 나가는 것은 도서 검색어와 표지 그림 요청뿐입니다."));
        p.Children.Add(Ui.Note($"버전 {typeof(SettingsView).Assembly.GetName().Version} · 기기 {host.Db.DeviceId[..8]}"));
        return Ui.Scroll(p);
    }

    private void Restore()
    {
        if (host.Store.Cards(true).Count > 0 || host.Store.Books().Count > 0)
            throw new InvalidOperationException("되살리기는 빈 자료에서만 할 수 있습니다. 지금 자료를 덮어쓰지 않기 위해서입니다. 새 자료 폴더(KNOWLBOOK_HOME)로 앱을 연 뒤 하세요.");
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Markdown 사본 폴더" };
        if (dlg.ShowDialog(main) != true) return;
        int n = MarkdownCopy.Restore(dlg.FolderName, host.Db);
        host.Db.RebuildFullText();
        host.Touch();
        main.SetStatus($"{n}개 행을 되살렸습니다.");
    }
}
