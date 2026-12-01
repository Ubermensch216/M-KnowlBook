using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using KnowlBook.Books;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.App;

/// <summary>
/// 나의 서재: books stand on shelves with their covers, grouped as 읽고 있는 책 · 읽은 책(연도별) · 읽고 싶은 책 · 그만 읽은 책.
/// A click opens the book; the right button moves it to another shelf.
/// </summary>
internal sealed class LibraryView(AppHost host, MainWindow main)
{
    private static readonly HashSet<string> Folded = ["dropped"];
    private static string _filter = "";
    private Store S => host.Store;
    private const double TileWidth = 132, CoverWidth = 112, CoverHeight = 162;

    public UIElement Build()
    {
        var page = new StackPanel();
        var add = Ui.Btn("+ 책 등록", () => { if (AddBookWindow.Show(host, main) is not null) main.Refresh(); }, true);
        var filter = Ui.Box(_filter, false, 0, "서재에서 찾기 (제목·저자)");
        filter.Width = 260;
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var title = Ui.H1("나의 서재");
        DockPanel.SetDock(title, Dock.Left);
        head.Children.Add(title);
        var tools = Ui.Row(filter, add);
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(tools);
        page.Children.Add(head);

        var shelves = new StackPanel();
        page.Children.Add(shelves);
        void Fill()
        {
            shelves.Children.Clear();
            var lib = S.Library();
            var books = lib.Books.Where(b => _filter.Trim().Length == 0 || b.Title.Contains(_filter.Trim(), StringComparison.OrdinalIgnoreCase)
                                                || b.Authors.Contains(_filter.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            if (lib.Books.Count == 0)
            {
                shelves.Children.Add(Ui.Card(Ui.Col(Ui.T("서재가 비어 있습니다.", 15, true),
                    Ui.Note("[+ 책 등록]에서 제목으로 검색하면 표지와 정보를 한 번에 불러옵니다. 둘러보려면 설정 > 예제 서재 넣기."))));
                return;
            }
            double width = Math.Max(400, main.ActualWidth - 170 - 60);
            int columns = Math.Max(2, (int)(width / (TileWidth + 18)));
            var reading = books.Where(b => b.Status == BookStatus.Reading).OrderByDescending(b => b.StartedOn, StringComparer.Ordinal).ThenByDescending(b => b.CreatedAt, StringComparer.Ordinal).ToList();
            Section(shelves, "reading", "읽고 있는 책", reading, lib, columns);
            var done = books.Where(b => b.Status == BookStatus.Done).OrderByDescending(b => b.FinishedOn ?? b.CreatedAt, StringComparer.Ordinal).ToList();
            var byYear = done.GroupBy(b => (b.FinishedOn ?? b.CreatedAt) is { Length: >= 4 } d ? d[..4] : "언젠가").ToList();
            shelves.Children.Add(SectionHeader("done", $"읽은 책", done.Count, 20));
            if (!Folded.Contains("done"))
                foreach (var y in byYear) Section(shelves, "done-" + y.Key, $"{y.Key}", y.ToList(), lib, columns, small: true);
            Section(shelves, "want", "읽고 싶은 책", books.Where(b => b.Status == BookStatus.Want).OrderByDescending(b => b.CreatedAt, StringComparer.Ordinal).ToList(), lib, columns);
            Section(shelves, "dropped", "그만 읽은 책", books.Where(b => b.Status == BookStatus.Dropped).ToList(), lib, columns);
        }
        filter.TextChanged += (_, _) => { _filter = filter.Text; Fill(); };
        Fill();
        var scroll = Ui.Scroll(page);
        int lastColumns = 0;
        scroll.SizeChanged += (_, e) =>
        {
            int cols = Math.Max(2, (int)((e.NewSize.Width - 60) / (TileWidth + 18)));
            if (lastColumns != 0 && cols != lastColumns) Fill();
            lastColumns = cols;
        };
        return scroll;
    }

    private UIElement SectionHeader(string key, string label, int count, double size)
    {
        var fold = new TextBlock { Text = Folded.Contains(key) ? "펼치기 ▾" : "접기 ▴", FontSize = 13, Foreground = Ui.Muted, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Bottom };
        fold.MouseLeftButtonUp += (_, _) => { if (!Folded.Remove(key)) Folded.Add(key); main.Refresh(); };
        var head = new DockPanel { Margin = new Thickness(0, size > 16 ? 22 : 10, 0, 6) };
        DockPanel.SetDock(fold, Dock.Right);
        head.Children.Add(fold);
        head.Children.Add(new TextBlock
        {
            Inlines = { new System.Windows.Documents.Run(label) { FontSize = size, FontWeight = FontWeights.SemiBold }, new System.Windows.Documents.Run($"  ({count})") { FontSize = 13, Foreground = Ui.Muted } },
        });
        return head;
    }

    private void Section(Panel parent, string key, string label, List<Book> books, Library lib, int columns, bool small = false)
    {
        if (books.Count == 0 && small) return;
        parent.Children.Add(SectionHeader(key, label, books.Count, small ? 15 : 20));
        if (Folded.Contains(key)) return;
        if (books.Count == 0)
        {
            parent.Children.Add(Ui.Note(key == "want" ? "읽고 싶은 책을 등록해 두면 여기에 꽂힙니다." : "없습니다."));
            return;
        }
        for (int i = 0; i < books.Count; i += columns)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 6, 0, 0) };
            foreach (var b in books.Skip(i).Take(columns)) row.Children.Add(Tile(b, lib));
            parent.Children.Add(row);
            parent.Children.Add(Shelf());
        }
    }

    /// <summary>The shelf board under each row of books.</summary>
    private static UIElement Shelf() => new Border
    {
        Height = 12, Margin = new Thickness(0, 0, 0, 18), CornerRadius = new CornerRadius(2),
        Background = new LinearGradientBrush(Color.FromRgb(0xFA, 0xFA, 0xFA), Color.FromRgb(0xDD, 0xDD, 0xDD), 90),
        BorderBrush = Ui.Hex("#CFCFCF"), BorderThickness = new Thickness(1),
        Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 3, Opacity = 0.25, Direction = 270 },
    };

    private UIElement Tile(Book b, Library lib)
    {
        var cover = Cover(host, b, CoverWidth, CoverHeight);
        var tags = new List<string>();
        if (b.GraduatedAt is not null) tags.Add("졸업");
        else if (lib.LonelyBooks.Contains(b.Id)) tags.Add("홀로");
        int cards = lib.Cards.Count(c => c.BookIds.Contains(b.Id));
        if (cards > 0) tags.Add($"카드 {cards}");
        var tile = new StackPanel { Width = TileWidth, Margin = new Thickness(0, 0, 18, 0), Cursor = Cursors.Hand, ToolTip = $"『{b.Title}』\n{b.Authors}" };
        tile.Children.Add(new Border { Child = cover, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Height = CoverHeight + 4 });
        tile.Children.Add(new TextBlock { Text = b.Title, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0), TextAlignment = TextAlignment.Center });
        tile.Children.Add(new TextBlock { Text = tags.Count > 0 ? string.Join(" · ", tags) : " ", FontSize = 10.5, Foreground = Ui.Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 4) });
        tile.MouseLeftButtonUp += (_, _) => { BookWindow.Show(host, main, b.Id); main.Refresh(); };
        var menu = new ContextMenu();
        foreach (var st in BookStatus.All.Where(s => s != b.Status))
        {
            var mi = new MenuItem { Header = BookStatus.Label(st) + " 책장으로" };
            mi.Click += (_, _) => Ui.Guard(() => { S.UpdateBook(b.Id, ("status", st)); host.Touch(); main.Refresh(); });
            menu.Items.Add(mi);
        }
        var entry = new MenuItem { Header = "등록 화면 열기" };
        entry.Click += (_, _) => EntryWindow.Open(host, main, b.Id);
        menu.Items.Add(new Separator());
        menu.Items.Add(entry);
        tile.ContextMenu = menu;
        return tile;
    }

    /// <summary>The cover picture, or a coloured spine-like placeholder with the title when there is none.</summary>
    public static FrameworkElement Cover(AppHost host, Book b, double w, double h)
    {
        var shadow = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 3, Opacity = 0.35, Direction = 300 };
        string path = b.CoverPath.Length > 0 ? Path.Combine(host.Home, b.CoverPath) : "";
        if (path.Length > 0 && File.Exists(path))
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                img.DecodePixelWidth = (int)(w * 2);
                img.UriSource = new Uri(path);
                img.EndInit();
                img.Freeze();
                return new Image { Source = img, Width = w, MaxHeight = h, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Bottom, Effect = shadow };
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException) { }
        }
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(b.Title));
        var color = Color.FromRgb((byte)(60 + hash[0] % 120), (byte)(60 + hash[1] % 120), (byte)(60 + hash[2] % 120));
        return new Border
        {
            Width = w, Height = h, Background = new LinearGradientBrush(color, Color.Multiply(color, 0.75f), 90), CornerRadius = new CornerRadius(2), Effect = shadow,
            Padding = new Thickness(10),
            Child = Ui.Col(new TextBlock { Text = b.Title, Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
                           new TextBlock { Text = b.Authors, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) }),
        };
    }
}

/// <summary>One book: cover, details, shelf, entry screen, graduation, the books it is connected to, its cards and pieces.</summary>
internal static class BookWindow
{
    public static void Show(AppHost host, MainWindow main, string bookId)
    {
        var w = Ui.Dialog(main, "책", 820, 760);
        void Render()
        {
            var s = host.Store;
            var b = s.Book(bookId);
            if (b is null) { w.Close(); return; }
            var lib = s.Library();
            var info = new StackPanel();
            info.Children.Add(Ui.T(b.Title, 21, true));
            info.Children.Add(Ui.Note(string.Join(" · ", new[] { b.Authors, b.Translators.Length > 0 ? b.Translators + " 옮김" : "", b.Publisher, b.PubDate }.Where(x => x.Length > 0))));
            if (b.Isbn13.Length > 0) info.Children.Add(Ui.Note("ISBN " + b.Isbn13));
            var status = Ui.Combo(BookStatus.All, BookStatus.Label, b.Status);
            status.SelectionChanged += (_, _) => Ui.Guard(() => { s.UpdateBook(b.Id, ("status", Ui.Picked<string>(status))); host.Touch(); Render(); });
            info.Children.Add(Ui.Row(Ui.T("책장: ", 13, true), status));
            var dates = new[] { b.StartedOn.Length > 0 ? "읽기 시작 " + b.StartedOn : "", b.FinishedOn is { } f ? "다 읽음 " + f : "" }.Where(x => x.Length > 0);
            info.Children.Add(Ui.Note(string.Join(" · ", dates)));
            if (b.ChangedMind.Length > 0) info.Children.Add(Ui.Card(Ui.T("이 책이 바꾼 내 생각: " + b.ChangedMind), Ui.AccentSoft));
            info.Children.Add(Ui.Row(Ui.Btn("등록 화면", () => EntryWindow.Open(host, w, b.Id), true), Ui.Btn("졸업식", () => { Graduate(host, w, b); Render(); }),
                Ui.Btn("정보 고치기", () => { if (AddBookWindow.Show(host, w, b) is not null) Render(); })));
            info.Children.Add(Ui.Row(Ui.BtnAsync("표지 바꾸기", async () => { await ChangeCover(host, w, b); Render(); }),
                Ui.Btn("휴지통으로", () =>
                {
                    if (!Ui.Confirm($"『{b.Title}』을 휴지통으로 옮길까요? 이 책의 카드와 연결은 그대로 남습니다.")) return;
                    s.DeleteBook(b.Id);
                    host.Touch();
                    w.Close();
                })));
            if (b.Description.Length > 0) info.Children.Add(Ui.Note(Text.Short(b.Description, 260)));

            var top = Ui.TwoColumns(new Border { Child = LibraryView.Cover(host, b, 150, 218), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left }, info, 1, 3);
            var p = new StackPanel();
            p.Children.Add(top);

            var mine = lib.Cards.Where(c => c.BookIds.Contains(b.Id)).ToList();
            var ids = mine.Select(c => c.Id).ToHashSet();
            var connected = lib.Links.Where(l => ids.Contains(l.AId) ^ ids.Contains(l.BId))
                .SelectMany(l => lib.ById.TryGetValue(ids.Contains(l.AId) ? l.BId : l.AId, out var o) ? o.BookIds : [])
                .Where(x => x != b.Id).GroupBy(x => x).OrderByDescending(g => g.Count()).ToList();
            p.Children.Add(Ui.H2("이어진 다른 책"));
            if (connected.Count == 0) p.Children.Add(Ui.Note(lib.LonelyBooks.Contains(b.Id) ? "아직 홀로 있는 책입니다. 대국이 이 책의 카드를 먼저 부릅니다." : "아직 없습니다."));
            foreach (var g in connected) p.Children.Add(Ui.T($"『{s.Book(g.Key)?.Title}』 — 연결 {g.Count()}개"));

            p.Children.Add(Ui.H2($"이 책의 카드 {mine.Count}장"));
            foreach (var c in mine)
            {
                var btn = Ui.Btn(c.Claim, () => { w.Close(); main.OpenCard(c.Id); });
                btn.HorizontalContentAlignment = HorizontalAlignment.Left;
                p.Children.Add(btn);
            }
            var pieces = s.Pieces(b.Id, includeArchived: true);
            p.Children.Add(Ui.H2($"담은 조각 {pieces.Count}개"));
            foreach (var x in pieces.TakeLast(40))
                p.Children.Add(Ui.T($"{(x.Kind == PieceKind.Excerpt ? ">" : PieceKind.Label(x.Kind) + ":")} {x.Text}{(x.Page.Length > 0 ? $" (p.{x.Page})" : "")}", 13, false, x.Kind == PieceKind.Excerpt ? Ui.Ink : Ui.Accent));
            w.Title = $"『{b.Title}』";
            w.Content = Ui.Scroll(p);
        }
        Render();
        w.ShowDialog();
    }

    private static async Task ChangeCover(AppHost host, Window owner, Book b)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "그림|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|모든 파일|*.*", Title = "표지 그림 (내가 찍거나 고른 그림)" };
        if (dlg.ShowDialog(owner) != true) return;
        string rel = await Task.Run(() => CoverStore.CopyFile(dlg.FileName, Path.Combine(host.Home, "covers"), b.Id));
        host.Store.UpdateBook(b.Id, ("cover_path", rel));
        host.Touch();
    }

    /// <summary>졸업식: three conditions, shown, never forced.</summary>
    public static void Graduate(AppHost host, Window owner, Book b)
    {
        var s = host.Store;
        var w = Ui.Dialog(owner, "졸업식", 560);
        var mind = Ui.Box(b.ChangedMind, true, 60, "이 책이 바꾼 내 생각 한 문장");
        var lib = s.Library();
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
                    if (b.Status != BookStatus.Done) s.UpdateBook(b.Id, ("status", BookStatus.Done));
                    s.Graduate(b.Id, mind.Text);
                    w.DialogResult = true;
                }, true), Ui.Btn("취소", () => w.DialogResult = false)),
            },
        };
        if (w.ShowDialog() == true) host.Touch();
    }
}

/// <summary>
/// 책 등록: type a title, ISBN or author and pick the result — title, authors, publisher, date, ISBN and cover come in at once.
/// Every field stays editable, and a book can be entered by hand when nothing is found or no search service is set up.
/// </summary>
internal static class AddBookWindow
{
    public static string? Show(AppHost host, Window owner, Book? editing = null)
    {
        var w = Ui.Dialog(owner, editing is null ? "책 등록" : "책 정보 고치기", 900, 720);
        var query = Ui.Box("", false, 0, "제목, 저자 또는 ISBN으로 검색");
        query.Width = 520;
        var results = Ui.List(250);
        var message = Ui.Note(BookSearchSettings.Describe(host));
        var title = Ui.Box(editing?.Title ?? ""); var authors = Ui.Box(editing?.Authors ?? ""); var translators = Ui.Box(editing?.Translators ?? "");
        var publisher = Ui.Box(editing?.Publisher ?? ""); var pubDate = Ui.Box(editing?.PubDate ?? ""); var isbn = Ui.Box(editing?.Isbn13 ?? "");
        var status = Ui.Combo(BookStatus.All, BookStatus.Label, editing?.Status ?? BookStatus.Reading);
        var coverBox = new Border { Width = 120, Height = 174, Background = Ui.Shade, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top };
        string coverUrl = "", description = editing?.Description ?? "";
        if (editing is not null) coverBox.Child = LibraryView.Cover(host, editing, 120, 174);
        string? saved = null;

        void Pick(BookHit h)
        {
            title.Text = h.Title; authors.Text = h.Authors; translators.Text = h.Translators; publisher.Text = h.Publisher;
            pubDate.Text = h.PubDate; isbn.Text = h.Isbn13; description = h.Description; coverUrl = h.CoverUrl;
            coverBox.Child = h.CoverUrl.Length > 0 ? new Image { Source = Remote(h.CoverUrl, 240), Stretch = Stretch.Uniform } : null;
        }

        async Task Search()
        {
            if (query.Text.Trim().Length == 0) return;
            var search = BookSearchSettings.Create(host);
            message.Text = $"{search.Name}에서 찾는 중…";
            results.Items.Clear();
            try
            {
                var hits = await search.SearchAsync(query.Text.Trim(), CancellationToken.None);
                foreach (var h in hits)
                {
                    var row = new DockPanel { Margin = new Thickness(2) };
                    var thumb = new Border { Width = 42, Height = 60, Background = Ui.Shade, Margin = new Thickness(0, 0, 10, 0), Child = h.CoverUrl.Length > 0 ? new Image { Source = Remote(h.CoverUrl, 84), Stretch = Stretch.Uniform } : null };
                    DockPanel.SetDock(thumb, Dock.Left);
                    row.Children.Add(thumb);
                    row.Children.Add(Ui.Col(Ui.T(h.Title, 14, true), Ui.Note(string.Join(" · ", new[] { h.Authors, h.Publisher, BookText.Year(h.PubDate), h.Isbn13 }.Where(x => x.Length > 0)))));
                    results.Items.Add(new ListBoxItem { Content = row, Tag = h, Padding = new Thickness(4) });
                }
                message.Text = hits.Count == 0 ? "찾은 책이 없습니다. 다른 말로 찾거나 아래에 직접 입력하세요." : $"{hits.Count}권을 찾았습니다 ({search.Name}). 고르면 아래에 채워집니다.";
            }
            catch (BookSearchException ex) { message.Text = ex.Message + " 아래에 직접 입력할 수도 있습니다."; }
            finally { (search as IDisposable)?.Dispose(); }
        }
        results.SelectionChanged += (_, _) => { if (results.SelectedItem is ListBoxItem { Tag: BookHit h }) Pick(h); };
        query.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Search(); };

        var fields = new StackPanel();
        fields.Children.Add(Ui.Labeled("제목 (필수)", title));
        fields.Children.Add(Ui.TwoColumns(Ui.Labeled("저자", authors), Ui.Labeled("옮긴이", translators)));
        fields.Children.Add(Ui.TwoColumns(Ui.Labeled("출판사", publisher), Ui.Labeled("출간일", pubDate)));
        fields.Children.Add(Ui.TwoColumns(Ui.Labeled("ISBN", isbn), Ui.Labeled("책장", status)));
        var coverCol = Ui.Col(coverBox, Ui.Btn("내 그림으로", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "그림|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" };
            if (dlg.ShowDialog(w) != true) return;
            coverUrl = "file:" + dlg.FileName;
            coverBox.Child = new Image { Source = new BitmapImage(new Uri(dlg.FileName)), Stretch = Stretch.Uniform };
        }));

        var save = Ui.BtnAsync(editing is null ? "서재에 꽂기" : "저장", async () =>
        {
            var s = host.Store;
            string st = Ui.Picked<string>(status)!;
            string id;
            if (editing is null)
            {
                if (s.BookByIsbn(isbn.Text) is { } dup && !Ui.Confirm($"『{dup.Title}』이(가) 이미 서재에 있습니다. 그래도 등록할까요?")) return;
                id = s.AddBook(title.Text, authors.Text, st, isbn.Text, publisher.Text, translators.Text, pubDate.Text, description, coverUrl.StartsWith("file:") ? "" : coverUrl);
            }
            else
            {
                id = editing.Id;
                if (title.Text.Trim().Length == 0) throw new RuleException("책 제목을 쓰세요.");
                s.UpdateBook(id, ("title", title.Text.Trim()), ("authors", authors.Text.Trim()), ("translators", translators.Text.Trim()), ("publisher", publisher.Text.Trim()),
                    ("pub_date", pubDate.Text.Trim()), ("isbn13", isbn.Text.Trim()), ("description", description), ("status", st));
            }
            if (coverUrl.Length > 0)
            {
                string dir = Path.Combine(host.Home, "covers");
                try
                {
                    string rel = coverUrl.StartsWith("file:") ? await Task.Run(() => CoverStore.CopyFile(coverUrl[5..], dir, id)) : await CoverStore.DownloadAsync(coverUrl, dir, id);
                    s.UpdateBook(id, ("cover_path", rel));
                }
                catch (Exception ex) when (ex is BookSearchException or System.Net.Http.HttpRequestException or IOException or TaskCanceledException)
                { MessageBox.Show(w, "책은 등록했지만 표지를 저장하지 못했습니다: " + ex.Message, "Knowledge Book"); }
            }
            host.Touch();
            saved = id;
            w.DialogResult = true;
        }, true);

        var stack = new StackPanel();
        stack.Children.Add(Ui.Row(query, Ui.BtnAsync("검색", Search, true)));
        stack.Children.Add(message);
        stack.Children.Add(results);
        stack.Children.Add(Ui.TwoColumns(coverCol, fields, 1, 4));
        stack.Children.Add(Ui.Row(save, Ui.Btn("취소", () => w.DialogResult = false)));
        w.Content = Ui.Scroll(stack);
        w.Loaded += (_, _) => (editing is null ? query : title).Focus();
        return w.ShowDialog() == true ? saved : null;
    }

    private static BitmapImage? Remote(string url, int decodeWidth)
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri(url);
            img.DecodePixelWidth = decodeWidth;
            img.EndInit();
            return img;
        }
        catch (Exception ex) when (ex is UriFormatException or NotSupportedException) { return null; }
    }
}

/// <summary>
/// Which book search service to use and its keys. Keys are typed by the user and stored encrypted for this Windows account (DPAPI), so a
/// copied database file does not reveal them.
/// </summary>
internal static class BookSearchSettings
{
    public static readonly (string Key, string Label)[] Providers = [("kakao", "카카오 책 검색"), ("naver", "네이버 책 검색"), ("google", "Google Books")];

    public static string Provider(AppHost host) => host.Db.Meta("books.provider") is { Length: > 0 } p ? p
        : Secret(host, "books.kakao_key").Length > 0 ? "kakao" : Secret(host, "books.naver_id").Length > 0 ? "naver" : "google";

    public static IBookSearch Create(AppHost host) => Provider(host) switch
    {
        "kakao" => new KakaoBookSearch(Secret(host, "books.kakao_key")),
        "naver" => new NaverBookSearch(Secret(host, "books.naver_id"), Secret(host, "books.naver_secret")),
        _ => new GoogleBookSearch(Secret(host, "books.google_key")),
    };

    public static string Describe(AppHost host)
    {
        string p = Provider(host);
        bool keyless = p == "google" && Secret(host, "books.google_key").Length == 0;
        return $"검색: {Providers.First(x => x.Key == p).Label}" + (keyless ? " (키 없이 쓰는 중 — 자주 한도에 걸립니다. 설정 > 도서 검색에서 카카오나 네이버 키를 넣으세요)" : "") + " · 검색어만 그 서비스로 보내집니다.";
    }

    public static string Secret(AppHost host, string key)
    {
        string? stored = host.Db.Meta(key);
        if (string.IsNullOrEmpty(stored)) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return ""; }
    }

    public static void SetSecret(AppHost host, string key, string value) =>
        host.Db.SetMeta(key, value.Trim().Length == 0 ? null : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value.Trim()), null, DataProtectionScope.CurrentUser)));
}
