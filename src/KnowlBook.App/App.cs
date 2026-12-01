using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;

namespace KnowlBook.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show("예기치 못한 문제가 생겼습니다. 쓰던 글은 자동 저장되어 있습니다.\n\n" + e.Exception.Message, "Knowledge Book", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        };
        using var host = new AppHost();
        if (args.Contains("--demo")) Data.SampleLibrary.Seed(host.Store);
        var main = new MainWindow(host);
        if (args.Contains("--selftest")) main.Loaded += async (_, _) =>
        {
            string outFile = args.SkipWhile(a => a != "--selftest").Skip(1).FirstOrDefault() ?? "selftest.txt";
            string result;
            try
            {
                var book = host.Store.Books().First(b => b.Status == Core.BookStatus.Reading);
                result = await EntryWindow.SelfTestAsync(host, main, book.Id);
            }
            catch (Exception ex) { result = "selftest failed: " + ex; }
            System.IO.File.WriteAllText(outFile, result);
            main.Close();
        };
        if (args.Contains("--screenshots")) main.Loaded += async (_, _) => await main.ShotsAsync(args.SkipWhile(a => a != "--screenshots").Skip(1).FirstOrDefault() ?? ".");
        return app.Run(main);
    }
}

/// <summary>The window with the screens of 기획서 8절 on the left.</summary>
internal sealed class MainWindow : Window
{
    private readonly AppHost _host;
    private readonly ContentControl _content = new();
    private readonly TextBlock _status = Ui.Note("");
    private readonly StackPanel _nav = new() { Margin = new Thickness(0, 12, 0, 0) };
    private string _current = "today";
    private readonly Dictionary<string, Func<UIElement>> _screens;
    private HotkeyRegistration? _hotkey;

    public MainWindow(AppHost host)
    {
        _host = host;
        Title = "Knowledge Book";
        Width = 1280; Height = 860; MinWidth = 900; MinHeight = 600;
        FontFamily = Ui.Font;
        Background = Ui.Paper;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _screens = new()
        {
            ["today"] = () => new TodayView(host, this).Build(),
            ["library"] = () => new LibraryView(host, this).Build(),
            ["inbox"] = () => new InboxView(host, this).Build(),
            ["cards"] = () => new CardsView(host, this).Build(),
            ["map"] = () => new MapView(host, this).Build(),
            ["questions"] = () => new QuestionsView(host, this).Build(),
            ["mybook"] = () => new MyBookView(host, this).Build(),
            ["metrics"] = () => new MetricsView(host).Build(),
            ["settings"] = () => new SettingsView(host, this).Build(),
        };
        var labels = new (string Key, string Label)[]
        {
            ("today", "오늘"), ("library", "나의 서재"), ("inbox", "담기함"), ("cards", "카드"), ("map", "지도"),
            ("questions", "화두"), ("mybook", "나의 책"), ("metrics", "지표"), ("settings", "설정"),
        };
        foreach (var (key, label) in labels)
        {
            var b = new Button
            {
                Content = label, Tag = key, FontSize = 15, Padding = new Thickness(18, 9, 18, 9), HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
                ToolTip = key switch
                {
                    "library" => "책장: 읽고 있는 책 · 읽은 책 · 읽고 싶은 책",
                    "inbox" => "책에서 옮겨 적은 발췌·생각 중 아직 지식 카드로 만들지 않은 조각",
                    "cards" => "내 말로 쓴 지식 카드",
                    _ => null,
                },
            };
            b.Click += (_, _) => Go(key);
            _nav.Children.Add(b);
        }
        var side = new DockPanel { Background = Ui.Shade, Width = 170 };
        var brand = new TextBlock { Text = "Knowledge Book", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(18, 18, 0, 0), Foreground = Ui.Accent };
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        var capture = Ui.Btn("빠른 담기", () => QuickCapture.Show(host, this));
        capture.Margin = new Thickness(12, 4, 12, 0);
        var lockBtn = Ui.Btn("잠그기", () => Ui.Guard(LockNow));
        lockBtn.Margin = new Thickness(12, 0, 12, 4);
        DockPanel.SetDock(lockBtn, Dock.Bottom);
        side.Children.Add(lockBtn);
        var captureKey = Ui.Note("어디서나 Ctrl+Shift+K");
        captureKey.Margin = new Thickness(14, 0, 0, 12);
        DockPanel.SetDock(captureKey, Dock.Bottom);
        side.Children.Add(captureKey);
        DockPanel.SetDock(capture, Dock.Bottom);
        side.Children.Add(capture);
        side.Children.Add(_nav);

        var root = new DockPanel();
        DockPanel.SetDock(side, Dock.Left);
        root.Children.Add(side);
        var bar = new Border { Child = _status, Padding = new Thickness(12, 4, 12, 4), BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(_content);
        Content = root;

        host.Status += s => Dispatcher.BeginInvoke(() => _status.Text = s);
        PreviewKeyDown += (_, _) => host.LastInput = DateTime.UtcNow;
        PreviewMouseDown += (_, _) => host.LastInput = DateTime.UtcNow;
        Loaded += (_, _) =>
        {
            host.Start();
            _hotkey = HotkeyRegistration.Register(this, ModifierKeys.Control | ModifierKeys.Shift, Key.K, () => QuickCapture.Show(host, this));
            if (_hotkey is null) _status.Text = "Ctrl+Shift+K 를 다른 프로그램이 쓰고 있어 전역 빠른 담기를 켜지 못했습니다.";
            PhotoWatcher.Start(host, this);
            if (!Unlock()) { Close(); return; }
            Go("today");
            _status.Text = $"자료 폴더: {host.Home}" + (host.Services is null ? " · 로컬 AI 꺼짐(앱은 그대로 동작)" : "");
        };
        Closed += (_, _) => { _hotkey?.Dispose(); PhotoWatcher.Stop(); };
    }

    public void Go(string key)
    {
        _current = key;
        foreach (Button b in _nav.Children)
        {
            bool on = (string)b.Tag == key;
            b.Background = on ? Ui.AccentSoft : Brushes.Transparent;
            b.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
        try { _content.Content = _screens[key](); }
        catch (Exception ex) { _content.Content = Ui.Scroll(Ui.Col(Ui.H1("화면을 열지 못했습니다"), Ui.T(ex.Message))); }
    }

    public void Refresh() => Go(_current);

    /// <summary>내용 잠금: with a password set, nothing is shown until it is given. Returns false when the user gives up.</summary>
    public bool Unlock()
    {
        string? stored = _host.Db.Meta("lock.hash");
        if (string.IsNullOrEmpty(stored)) return true;
        _content.Content = Ui.Scroll(Ui.Col(Ui.H1("잠겨 있습니다")));
        while (true)
        {
            var w = Ui.Dialog(this, "잠금 풀기", 380);
            var box = new PasswordBox { FontSize = 14, Margin = new Thickness(0, 4, 0, 8) };
            bool ok = false;
            var b = Ui.Btn("열기", () => { ok = Core.ContentLock.Verify(box.Password, stored); w.DialogResult = true; }, true);
            b.IsDefault = true;
            w.Content = new StackPanel { Margin = new Thickness(16), Children = { Ui.T("비밀번호"), box, Ui.Row(b, Ui.Btn("닫기", () => w.DialogResult = false)) } };
            w.Loaded += (_, _) => box.Focus();
            if (w.ShowDialog() != true) return false;
            if (ok) return true;
            MessageBox.Show(this, "비밀번호가 맞지 않습니다.", "Knowledge Book");
        }
    }

    public void LockNow()
    {
        if (string.IsNullOrEmpty(_host.Db.Meta("lock.hash"))) throw new InvalidOperationException("설정에서 비밀번호를 먼저 정하세요.");
        if (Unlock()) Refresh(); else Close();
    }

    public void SetStatus(string text) => _status.Text = text;

    /// <summary>Opens a card in the cards screen.</summary>
    public void OpenCard(string cardId)
    {
        CardsView.Selected = cardId;
        Go("cards");
    }

    /// <summary>Saves a picture of every screen (for the docs and for checking the build).</summary>
    public async Task ShotsAsync(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        foreach (var key in _screens.Keys)
        {
            Go(key);
            await Task.Delay(400);
            UpdateLayout();
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render((Visual)Content);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = System.IO.File.Create(System.IO.Path.Combine(dir, key + ".png"));
            enc.Save(fs);
        }
        Close();
    }
}

/// <summary>A system-wide hotkey through RegisterHotKey (works while another program has the focus).</summary>
internal sealed class HotkeyRegistration : IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    private const int Id = 0x4B42;
    private readonly HwndSource _source;
    private readonly Action _action;

    private HotkeyRegistration(HwndSource source, Action action) { _source = source; _action = action; }

    public static HotkeyRegistration? Register(Window w, ModifierKeys mods, Key key, Action action)
    {
        var helper = new WindowInteropHelper(w);
        var source = HwndSource.FromHwnd(helper.Handle);
        uint m = (mods.HasFlag(ModifierKeys.Control) ? 2u : 0) | (mods.HasFlag(ModifierKeys.Shift) ? 4u : 0) | (mods.HasFlag(ModifierKeys.Alt) ? 1u : 0) | 0x4000u;
        if (!RegisterHotKey(helper.Handle, Id, m, (uint)KeyInterop.VirtualKeyFromKey(key))) return null;
        var reg = new HotkeyRegistration(source, action);
        source.AddHook(reg.Hook);
        return reg;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0312 && wParam.ToInt32() == Id) { _action(); handled = true; }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        _source.RemoveHook(Hook);
        UnregisterHotKey(_source.Handle, Id);
    }
}
