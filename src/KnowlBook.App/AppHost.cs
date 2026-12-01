using System.IO;
using System.Windows.Threading;
using KnowlBook.Ai;
using KnowlBook.Core;
using KnowlBook.Data;

namespace KnowlBook.App;

/// <summary>
/// The app's state: the database, the local AI (if switched on) and the background chores — daily backup, the Markdown copy, archiving
/// the inbox, the weekly issue and the AI queue. Lives as long as the main window.
/// </summary>
internal sealed class AppHost : IDisposable
{
    public string Home { get; }
    public Db Db { get; }
    public Store Store { get; }
    public BackgroundWorker Worker { get; }
    public event Action? Changed;
    public event Action<string>? Status;
    private OllamaClient? _client;
    private AiServices? _services;
    private readonly DispatcherTimer _chores;
    private CancellationTokenSource _workCts = new();
    private bool _dirty;
    public DateTime LastInput { get; set; } = DateTime.UtcNow;

    public string BackupDir => Path.Combine(Home, "backups");
    public string CopyDir => Path.Combine(Home, "markdown");

    public AppHost()
    {
        // 내 PC, 내 파일 (P8): everything lives in one folder the user can see and copy
        Home = Environment.GetEnvironmentVariable("KNOWLBOOK_HOME") is { Length: > 0 } h ? h
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KnowledgeBook");
        Directory.CreateDirectory(Home);
        Db = new Db(Path.Combine(Home, "knowlbook.db"));
        Store = new Store(Db);
        Worker = new BackgroundWorker(Store, () => Services) { UserBusy = () => (DateTime.UtcNow - LastInput).TotalSeconds < 3 };
        Worker.Status += s => Status?.Invoke(s);
        _chores = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _chores.Tick += (_, _) => Chores();
    }

    public void Start()
    {
        Store.ArchiveOldInbox();
        if (!Directory.Exists(CopyDir)) _dirty = true;      // first start (or the copy was removed): write it at the next chore and on exit
        DailyBackup();
        WeeklyIssueIfDue();
        _chores.Start();
        Worker.Scan();
        Kick();
    }

    public AiSettings AiSettings => Ai.AiSettings.Load(Db);

    /// <summary>The local AI, or null when switched off or misconfigured. Everything works without it (기획서 9절).</summary>
    public AiServices? Services
    {
        get
        {
            var s = AiSettings;
            if (!s.Enabled) return null;
            if (_services is not null && _client is not null && _client.Model == s.Model && _client.EmbedModel == s.EmbedModel) return _services;
            try
            {
                _client?.Dispose();
                _client = new OllamaClient(s);
                return _services = new AiServices(_client, Store);
            }
            catch (AiException) { return null; }
        }
    }

    public void ResetAi()
    {
        _client?.Dispose();
        _client = null;
        _services = null;
    }

    public Dictionary<(string, string), float[]> Vectors() => Services?.Vectors() ?? [];

    public Library Library() => Store.Library(Vectors());

    /// <summary>Call after any write: refreshes screens, queues AI work for a changed card, marks the Markdown copy stale.</summary>
    public void Touch(string? cardId = null)
    {
        _dirty = true;
        if (cardId is not null) Worker.CardChanged(cardId);
        Changed?.Invoke();
        Kick();
    }

    /// <summary>Runs the AI queue in the background (one job at a time, yields while the user types).</summary>
    public void Kick()
    {
        if (Services is null || Worker.Pending == 0) return;
        var ct = _workCts.Token;
        _ = Task.Run(async () =>
        {
            await Task.Delay(1500, ct);
            await Worker.RunAsync(ct);
        }, ct).ContinueWith(_ => { }, TaskScheduler.Default);
    }

    private void Chores()
    {
        if (_dirty) { WriteCopy(); _dirty = false; }
        DailyBackup();
        Kick();
    }

    public int WriteCopy()
    {
        try { return MarkdownCopy.Export(Db, CopyDir); }
        catch (IOException ex) { Status?.Invoke("Markdown 사본을 쓰지 못했습니다: " + ex.Message); return 0; }
    }

    private void DailyBackup()
    {
        string today = DateTime.Now.ToString("yyyy-MM-dd");
        if (Db.Meta("backup.last") == today) return;
        try
        {
            Db.Backup(BackupDir);
            Db.SetMeta("backup.last", today);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        { Status?.Invoke("백업하지 못했습니다: " + ex.Message); }
    }

    /// <summary>주간호: from Monday on, last week's issue is written once if it is missing (the app counts; my note is optional).</summary>
    private void WeeklyIssueIfDue()
    {
        var lastWeek = WeeklyIssue.WeekStart(DateTime.Now).AddDays(-7);
        string id = lastWeek.ToString("yyyy-MM-dd");
        if (Store.Issues().Any(i => i.WeekStart == id)) return;
        var lib = Store.Library();
        bool InWeek(string at) => DateTime.TryParse(at, out var d) && d.ToLocalTime() >= lastWeek && d.ToLocalTime() < lastWeek.AddDays(7);
        if (!lib.Cards.Any(c => InWeek(c.CreatedAt)) && !lib.Links.Any(l => InWeek(l.CreatedAt))) return;     // a quiet week gets no issue
        Store.SaveIssue(lastWeek, WeeklyIssue.Build(lastWeek, lib, Store.Insights()), "");
    }

    public string Today => DateTime.Now.ToString("yyyy-MM-dd");

    public void Dispose()
    {
        _chores.Stop();
        _workCts.Cancel();
        if (_dirty) WriteCopy();
        _client?.Dispose();
        Db.Dispose();
    }
}
