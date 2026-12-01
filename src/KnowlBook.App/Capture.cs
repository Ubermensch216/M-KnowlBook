using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KnowlBook.Core;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using WinBitmapDecoder = Windows.Graphics.Imaging.BitmapDecoder;

namespace KnowlBook.App;

/// <summary>
/// 직접 등록 — the one entrance of the system (기획서 3절 ①). Keyboard only: Enter saves the piece and starts the next, Shift+Enter is a
/// line break, Ctrl+Enter saves the piece and opens a card with it. The first character says what the piece is, pages carry over, and
/// the unsaved text is stored as it is typed (the save timer is 300 ms, so a crash loses under a second).
/// </summary>
internal sealed class EntryWindow : Window
{
    private readonly AppHost _host;
    private readonly string _bookId;
    private readonly TextBox _input;
    private readonly ListBox _saved = Ui.List(380);
    private readonly TextBlock _pageLabel = Ui.Note("");
    private readonly DispatcherTimer _draftTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private string _page = "";
    private string? _lastExcerpt;

    public static void Open(AppHost host, Window owner, string bookId) => new EntryWindow(host, owner, bookId).Show();

    /// <summary>
    /// Self-check of the keyboard path (M1 완료 조건): types 30 pieces with real Enter key events, a Shift+Enter line break and a
    /// Ctrl-less flow, then checks what was saved and that unsaved text reaches the draft within a second.
    /// </summary>
    public static async Task<string> SelfTestAsync(AppHost host, Window owner, string bookId)
    {
        var w = new EntryWindow(host, owner, bookId);
        w.Show();
        await Task.Delay(300);
        int before = host.Store.Pieces(bookId, includeArchived: true).Count;
        void Press(Key key, ModifierKeys mods = ModifierKeys.None)
        {
            var src = PresentationSource.FromVisual(w._input)!;
            var e = new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            w._fakeModifiers = mods;
            w._input.RaiseEvent(e);
            w._fakeModifiers = null;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 1; i <= 30; i++)
        {
            w._input.Text = i % 3 == 0 ? $"! 생각 {i}" : $"> 발췌 문장 {i}" + (i % 10 == 1 ? $" p.{100 + i}" : "");
            w._input.CaretIndex = w._input.Text.Length;
            Press(Key.Enter);
        }
        sw.Stop();
        w._input.Text = "첫 줄";
        w._input.CaretIndex = w._input.Text.Length;
        Press(Key.Enter, ModifierKeys.Shift);
        bool lineBreak = w._input.Text == "첫 줄" + "\n";
        w._input.Text = "저장 전에 꺼지는 글";
        await Task.Delay(800);                                   // the draft timer is 300 ms
        var draft = host.Store.Draft(bookId);
        var pieces = host.Store.Pieces(bookId, includeArchived: true);
        int added = pieces.Count - before;
        var last = pieces.TakeLast(30).ToList();
        bool attached = last.Where(p => p.Kind != PieceKind.Excerpt).All(p => p.ExcerptId is not null);
        bool pages = last.All(p => p.Page.Length > 0);
        w.Close();
        return $"entry: added {added}/30 in {sw.ElapsedMilliseconds} ms, thoughts attached {attached}, pages carried {pages}, shift+enter line break {lineBreak}, " +
               $"draft saved within 0.8 s {draft?.Text == "저장 전에 꺼지는 글"}";
    }

    private ModifierKeys? _fakeModifiers;
    private ModifierKeys Modifiers => _fakeModifiers ?? Keyboard.Modifiers;

    private EntryWindow(AppHost host, Window owner, string bookId)
    {
        _host = host;
        _bookId = bookId;
        var book = host.Store.Book(bookId)!;
        Title = $"『{book.Title}』 등록";
        Owner = owner; Width = 860; Height = 720; FontFamily = Ui.Font; Background = Ui.Paper;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var pieces = host.Store.Pieces(bookId, includeArchived: true);
        foreach (var p in pieces) _saved.Items.Add(Line(p.Kind, p.Text, p.Page));
        _page = pieces.LastOrDefault()?.Page ?? "";
        _lastExcerpt = pieces.LastOrDefault(p => p.Kind == PieceKind.Excerpt)?.Id;

        _input = Ui.Box("", true, 70, "> 발췌   ! 깨달음   ? 질문   x 반론   ~ 떠오른 것   = 적용     (끝에 p.41 이면 쪽수)");
        _input.AcceptsReturn = false;            // Enter is handled below; Shift+Enter inserts a line break
        if (host.Store.Draft(bookId) is { } draft)
        {
            _input.Text = draft.Text;
            if (draft.Page.Length > 0) _page = draft.Page;
            _input.CaretIndex = _input.Text.Length;
        }
        _input.PreviewKeyDown += OnKey;
        _input.TextChanged += (_, _) => { _draftTimer.Stop(); _draftTimer.Start(); };
        DataObject.AddPastingHandler(_input, OnPaste);
        _draftTimer.Tick += (_, _) => { _draftTimer.Stop(); SaveDraft(); };
        Closing += (_, _) => SaveDraft();

        var help = Ui.Note("Enter 다음 조각 · Shift+Enter 줄바꿈 · Ctrl+Enter 이 조각을 카드로 · 생각 조각은 바로 위 발췌에 붙습니다 · 여러 문단을 붙여넣으면 나눠서 미리 보여 줍니다");
        var memory = Ui.Btn("기억으로 등록", RegisterFromMemory);
        var ocr = Ui.BtnAsync("사진에서 글자 읽기", async () => await OcrInto(this, host, bookId));
        var root = new DockPanel { Margin = new Thickness(16) };
        var top = Ui.Col(Ui.H2(Title), Ui.Row(memory, ocr));
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        var bottom = Ui.Col(_pageLabel, _input, help);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(_saved);
        Content = root;
        UpdatePage();
        Loaded += (_, _) => { _input.Focus(); Scroll(); };
    }

    private static ListBoxItem Line(string kind, string text, string page)
    {
        char mark = EntryParser.Marks.FirstOrDefault(m => m.Kind == kind).Mark;
        return Ui.Item($"{(mark == default ? '>' : mark)} {text}{(page.Length > 0 ? $"   p.{page}" : "")}", kind, kind == PieceKind.Excerpt ? Ui.Ink : Ui.Accent);
    }

    private void UpdatePage() => _pageLabel.Text = _page.Length > 0 ? $"현재 쪽수 p.{_page} (다음 조각이 이어받음)" : "쪽수 없음 — 조각 끝에 p.41 처럼 쓰면 정해집니다";

    private void Scroll()
    {
        if (_saved.Items.Count > 0) _saved.ScrollIntoView(_saved.Items[^1]);
    }

    private void SaveDraft() => _host.Store.SaveDraft(_bookId, _input.Text, _page);

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (Modifiers.HasFlag(ModifierKeys.Shift))
        {
            int at = _input.CaretIndex;
            _input.Text = _input.Text.Insert(at, "\n");
            _input.CaretIndex = at + 1;
            e.Handled = true;
            return;
        }
        e.Handled = true;
        bool toCard = Modifiers.HasFlag(ModifierKeys.Control);
        Ui.Guard(() => Commit(toCard));
    }

    private void Commit(bool toCard)
    {
        string text = _input.Text.Trim();
        if (text.Length == 0) return;
        var piece = EntryParser.Parse([text.Replace("\n", " ")], _page).SingleOrDefault();
        if (piece is null) return;
        string id;
        if (piece.Kind == PieceKind.Excerpt) id = _lastExcerpt = _host.Store.AddExcerpt(_bookId, piece.Text, piece.Page);
        else id = _host.Store.AddThought(_bookId, _lastExcerpt, piece.Kind, piece.Text, piece.Page);
        _page = piece.Page;
        _saved.Items.Add(Line(piece.Kind, piece.Text, piece.Page));
        _input.Clear();
        SaveDraft();
        UpdatePage();
        Scroll();
        _host.Touch();
        if (toCard)
            CardEditor.Open(_host, this, [piece.Kind == PieceKind.Excerpt ? new Data.Store.SourceRef(id, null) : new Data.Store.SourceRef(null, id)]);
    }

    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text) return;
        if (!text.Replace("\r\n", "\n").Contains("\n\n")) return;     // one paragraph: let it paste normally
        e.CancelCommand();
        var pieces = EntryParser.SplitPaste(text, _page);
        if (Preview(this, pieces) is { } confirmed)
        {
            _host.Store.SavePieces(_bookId, confirmed, "paste");
            foreach (var p in confirmed) _saved.Items.Add(Line(p.Kind, p.Text, p.Page));
            _page = EntryParser.LastPage(confirmed, _page);
            _lastExcerpt = _host.Store.Pieces(_bookId).LastOrDefault(p => p.Kind == PieceKind.Excerpt)?.Id;
            UpdatePage();
            Scroll();
            _host.Touch();
        }
    }

    /// <summary>Shows the pieces a paste or a photo would become, editable, and returns them when confirmed.</summary>
    public static List<Piece>? Preview(Window owner, List<Piece> pieces)
    {
        var w = Ui.Dialog(owner, "나눠서 등록하기 — 미리 보기", 720, 560);
        var box = Ui.Box(string.Join("\n\n", pieces.Select(p =>
        {
            char mark = EntryParser.Marks.FirstOrDefault(m => m.Kind == p.Kind).Mark;
            return (p.Kind == PieceKind.Excerpt ? "" : mark + " ") + p.Text + (p.Page.Length > 0 ? " p." + p.Page : "");
        })), true, 380);
        List<Piece>? result = null;
        var count = Ui.Note($"{pieces.Count}개 조각. 빈 줄로 나뉩니다. 고친 뒤 저장하세요.");
        box.TextChanged += (_, _) => count.Text = $"{EntryParser.SplitPaste(box.Text).Count}개 조각. 빈 줄로 나뉩니다. 고친 뒤 저장하세요.";
        w.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children = { Ui.Col(count, box, Ui.Row(Ui.Btn("저장", () => { result = EntryParser.SplitPaste(box.Text, pieces.FirstOrDefault()?.Page ?? ""); w.DialogResult = true; }, true), Ui.Btn("취소", () => w.DialogResult = false))) },
        };
        return w.ShowDialog() == true ? result : null;
    }

    /// <summary>기억으로 등록: without opening the book, the three thoughts that remain.</summary>
    private void RegisterFromMemory()
    {
        var w = Ui.Dialog(this, "기억으로 등록", 560);
        var boxes = Enumerable.Range(0, 3).Select(i => Ui.Box("", true, 50, $"지금 남아 있는 생각 {i + 1}")).ToList();
        var stack = new StackPanel { Margin = new Thickness(16) };
        stack.Children.Add(Ui.T("책을 펴지 않고, 지금 남아 있는 생각 세 가지만 쓰세요. 남아 있는 것이 곧 지식입니다.", 14));
        foreach (var b in boxes) stack.Children.Add(b);
        stack.Children.Add(Ui.Row(Ui.Btn("저장", () =>
        {
            _host.Store.RegisterFromMemory(_bookId, boxes.Select(b => b.Text));
            foreach (var b in boxes.Where(b => b.Text.Trim().Length > 0)) _saved.Items.Add(Line(PieceKind.Insight, b.Text.Trim(), ""));
            _host.Touch();
            w.DialogResult = true;
        }, true), Ui.Btn("취소", () => w.DialogResult = false)));
        w.Content = stack;
        w.ShowDialog();
    }

    public static async Task OcrInto(Window owner, AppHost host, string? bookId)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "그림|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff;*.heic|모든 파일|*.*" };
        string? text;
        if (dlg.ShowDialog(owner) == true) text = (await Ocr.ReadFileAsync(dlg.FileName)).Text;
        else if (Clipboard.ContainsImage() && Ui.Confirm("클립보드의 그림에서 글자를 읽을까요?")) text = (await Ocr.ReadBitmapAsync(Clipboard.GetImage()!)).Text;
        else return;
        if (text.Trim().Length == 0) throw new InvalidOperationException("그림에서 글자를 찾지 못했습니다.");
        var pieces = EntryParser.SplitPaste(text);
        if (Preview(owner, pieces) is { } ok)
        {
            host.Store.SavePieces(bookId, ok, "ocr");
            host.Touch();
        }
    }
}

/// <summary>빠른 담기: from anywhere (Ctrl+Shift+K). The only required field is the book, and even that can be 미분류.</summary>
internal static class QuickCapture
{
    private static Window? _open;

    public static void Show(AppHost host, Window owner)
    {
        if (_open is not null) { _open.Activate(); return; }
        var books = host.Store.Books().Where(b => b.Status != BookStatus.Dropped).ToList();
        string? last = host.Db.Meta("capture.last_book");
        var w = Ui.Dialog(null, "빠른 담기", 520);
        w.Topmost = true;
        var combo = Ui.Combo(new Book?[] { null }.Concat(books), b => b is null ? "미분류" : $"『{b.Title}』", books.FirstOrDefault(b => b.Id == last));
        var box = Ui.Box("", true, 90, "> 발췌 또는 ! 깨달음 ... (끝에 p.41)");
        void Save()
        {
            var book = Ui.Picked<Book?>(combo);
            var pieces = EntryParser.SplitPaste(box.Text);
            if (pieces.Count == 0) return;
            host.Store.SavePieces(book?.Id, pieces, "typed");
            host.Db.SetMeta("capture.last_book", book?.Id);
            host.Touch();
            w.Close();
        }
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Ui.Guard(Save); }
            if (e.Key == Key.Escape) w.Close();
        };
        w.Content = new StackPanel { Margin = new Thickness(16), Children = { Ui.T("어디서나 담기 — 담기함으로 갑니다"), combo, box, Ui.Note("Ctrl+Enter 저장 · Esc 닫기 · 빈 줄로 여러 조각"), Ui.Row(Ui.Btn("저장", Save, true)) } };
        w.Loaded += (_, _) => { box.Focus(); w.Activate(); };
        w.Closed += (_, _) => _open = null;
        _open = w;
        w.Show();
    }
}

/// <summary>사진 폴더 감시: a picture saved into the watched folder is read and put in the inbox as 미분류 excerpts.</summary>
internal static class PhotoWatcher
{
    private static FileSystemWatcher? _watcher;
    private static readonly string[] Ext = [".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff"];

    public static void Start(AppHost host, MainWindow main)
    {
        Stop();
        string? dir = host.Db.Meta("photo.folder");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        _watcher = new FileSystemWatcher(dir) { IncludeSubdirectories = false, EnableRaisingEvents = true };
        _watcher.Created += (_, e) =>
        {
            if (!Ext.Contains(Path.GetExtension(e.FullPath).ToLowerInvariant())) return;
            main.Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await Task.Delay(1500);                     // let the copy finish
                    var r = await Ocr.ReadFileAsync(e.FullPath);
                    if (r.Text.Trim().Length == 0) return;
                    host.Store.SavePieces(null, EntryParser.SplitPaste(r.Text), "ocr");
                    host.Touch();
                    main.SetStatus($"사진에서 글자를 읽어 담기함에 넣었습니다: {Path.GetFileName(e.FullPath)}");
                }
                catch (Exception ex) { main.SetStatus("사진을 읽지 못했습니다: " + ex.Message); }
            });
        };
    }

    public static void Stop()
    {
        _watcher?.Dispose();
        _watcher = null;
    }
}

/// <summary>Windows' own OCR (D7): offline, nothing leaves the PC, the picture is not kept. Korean needs the Korean language pack.</summary>
internal static class Ocr
{
    public sealed record Reading(string Text, int Lines);

    public static async Task<Reading> ReadFileAsync(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidOperationException("파일을 찾을 수 없습니다.");
        if (info.Length > 20L * 1024 * 1024) throw new InvalidOperationException("그림이 너무 큽니다 (최대 20MB).");
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await ReadAsync(fs);
    }

    public static async Task<Reading> ReadBitmapAsync(BitmapSource bitmap)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var ms = new MemoryStream();
        enc.Save(ms);
        ms.Position = 0;
        return await ReadAsync(ms);
    }

    private static async Task<Reading> ReadAsync(Stream image)
    {
        var engine = OcrEngine.TryCreateFromLanguage(new Language("ko")) ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("이 컴퓨터에는 쓸 수 있는 글자 인식 엔진이 없습니다. Windows 설정에서 한국어 언어 팩을 설치하세요.");
        try
        {
            using var ras = WindowsRuntimeStreamExtensions.AsRandomAccessStream(image);
            var decoder = await WinBitmapDecoder.CreateAsync(ras);
            uint max = OcrEngine.MaxImageDimension;
            SoftwareBitmap bmp;
            if (decoder.PixelWidth > max || decoder.PixelHeight > max)
            {
                double scale = Math.Min((double)max / decoder.PixelWidth, (double)max / decoder.PixelHeight);
                var tr = new BitmapTransform { ScaledWidth = (uint)(decoder.PixelWidth * scale), ScaledHeight = (uint)(decoder.PixelHeight * scale) };
                bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, tr, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
            }
            else bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(bmp);
            // a book page comes back as lines: join them into one paragraph per block, keeping sentence ends as breaks between pieces
            var text = string.Join("\n", result.Lines.Select(l => l.Text));
            return new Reading(OcrText.Clean(text), result.Lines.Count);
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException("그림을 읽지 못했습니다. PNG·JPG 같은 그림 파일인지 확인하세요. (" + ex.Message + ")");
        }
    }
}

/// <summary>Book text from OCR: the lines of one block are joined into one paragraph (the preview lets the user split it).</summary>
internal static class OcrText
{
    public static string Clean(string raw)
    {
        var lines = raw.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).ToList();
        var paragraphs = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (var l in lines)
        {
            if (l.Length == 0) { Flush(); continue; }
            if (current.Length > 0) current.Append(' ');
            current.Append(l);
        }
        Flush();
        return string.Join("\n\n", paragraphs);

        void Flush()
        {
            if (current.Length == 0) return;
            paragraphs.Add(current.ToString());
            current.Clear();
        }
    }
}
