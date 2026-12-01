using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KnowlBook.Books;

/// <summary>One book as a search service describes it. Everything is plain text; the cover is a web address until it is saved.</summary>
public sealed record BookHit(string Title, string Authors, string Translators, string Publisher, string PubDate, string Isbn13, string CoverUrl, string Description, string Source);

public sealed class BookSearchException(string message) : Exception(message);

/// <summary>
/// A book search service (구현 계획 D12, 교체 가능). Only the words typed in the search box leave the PC — never cards or notes (R6).
/// </summary>
public interface IBookSearch
{
    string Name { get; }
    Task<IReadOnlyList<BookHit>> SearchAsync(string query, CancellationToken ct);
}

public static partial class BookText
{
    [GeneratedRegex("<[^>]+>")] private static partial Regex Tags();
    [GeneratedRegex(@"\d{13}")] private static partial Regex Isbn13Pattern();
    [GeneratedRegex(@"^\d{9}[\dXx]$")] private static partial Regex Isbn10Pattern();

    /// <summary>Removes the &lt;b&gt; highlights some services add and decodes entities.</summary>
    public static string Clean(string? s) => WebUtility.HtmlDecode(Tags().Replace(s ?? "", "")).Trim();

    /// <summary>The 13-digit ISBN from "8936434120 9788936434120", "9788936434120" or a 10-digit one.</summary>
    public static string Isbn13(string? raw)
    {
        raw ??= "";
        var m = Isbn13Pattern().Match(raw.Replace("-", ""));
        if (m.Success) return m.Value;
        var ten = raw.Replace("-", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(x => Isbn10Pattern().IsMatch(x));
        if (ten is null) return "";
        string core = "978" + ten[..9];
        int sum = core.Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum();
        return core + ((10 - sum % 10) % 10);
    }

    /// <summary>"2024-03-05T00:00:00.000+09:00", "20240305", "2024-03" → "2024-03-05" / "2024-03" / "2024".</summary>
    public static string Date(string? raw)
    {
        raw = (raw ?? "").Trim();
        if (raw.Length >= 10 && raw[4] == '-') return raw[..10];
        if (raw.Length == 8 && raw.All(char.IsDigit)) return $"{raw[..4]}-{raw[4..6]}-{raw[6..]}";
        return raw.Length >= 4 ? raw[..Math.Min(raw.Length, 7)] : raw;
    }

    public static string Year(string pubDate) => pubDate.Length >= 4 ? pubDate[..4] : "";
}

/// <summary>What the three services share: one HTTP client, a time limit, a size limit and messages for the user.</summary>
public abstract class HttpBookSearch : IBookSearch, IDisposable
{
    private readonly HttpClient _http;
    public abstract string Name { get; }

    protected HttpBookSearch(HttpMessageHandler? handler)
    {
        handler ??= new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(5) };
        _http = new HttpClient(handler, true) { Timeout = TimeSpan.FromSeconds(10) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("KnowledgeBook/1.0");
    }

    protected async Task<JsonDocument> GetAsync(string url, IEnumerable<(string, string)> headers, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        HttpResponseMessage resp;
        try { resp = await _http.SendAsync(req, ct); }
        catch (HttpRequestException) { throw new BookSearchException($"{Name}에 연결할 수 없습니다. 인터넷 연결을 확인하세요."); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new BookSearchException($"{Name}이(가) 10초 안에 답하지 않았습니다."); }
        using (resp)
        {
            int status = (int)resp.StatusCode;
            if (status is 401 or 403) throw new BookSearchException($"{Name} 인증키가 맞지 않거나 이 검색을 쓸 권한이 없습니다. 설정 > 도서 검색에서 확인하세요.");
            if (status == 429) throw new BookSearchException($"{Name}의 호출 한도를 넘었습니다. 잠시 뒤 다시 하거나 다른 검색 서비스를 고르세요.");
            if (status is < 200 or >= 300) throw new BookSearchException($"{Name}이(가) 오류로 답했습니다 (HTTP {status}).");
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length > 2 * 1024 * 1024) throw new BookSearchException($"{Name}의 답이 너무 큽니다.");
            try { return JsonDocument.Parse(bytes); }
            catch (JsonException) { throw new BookSearchException($"{Name}의 답을 읽을 수 없습니다."); }
        }
    }

    protected static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? "", JsonValueKind.Number => v.GetRawText(), _ => "" } : "";

    protected static string Join(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? string.Join(", ", v.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x))) : "";

    public abstract Task<IReadOnlyList<BookHit>> SearchAsync(string query, CancellationToken ct);

    public void Dispose() => _http.Dispose();
}

/// <summary>카카오 책 검색 (dapi.kakao.com/v3/search/book). REST API 키가 필요합니다.</summary>
public sealed class KakaoBookSearch(string restKey, HttpMessageHandler? handler = null) : HttpBookSearch(handler)
{
    public override string Name => "카카오 책 검색";

    public override async Task<IReadOnlyList<BookHit>> SearchAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(restKey)) throw new BookSearchException("카카오 REST API 키를 설정에 넣으세요.");
        using var doc = await GetAsync($"https://dapi.kakao.com/v3/search/book?size=20&query={Uri.EscapeDataString(query)}", [("Authorization", "KakaoAK " + restKey.Trim())], ct);
        if (!doc.RootElement.TryGetProperty("documents", out var docs)) return [];
        return docs.EnumerateArray().Select(d => new BookHit(BookText.Clean(Str(d, "title")), Join(d, "authors"), Join(d, "translators"), BookText.Clean(Str(d, "publisher")),
            BookText.Date(Str(d, "datetime")), BookText.Isbn13(Str(d, "isbn")), Str(d, "thumbnail"), BookText.Clean(Str(d, "contents")), Name)).ToList();
    }
}

/// <summary>네이버 책 검색 (openapi.naver.com/v1/search/book.json). Client ID와 Secret이 필요합니다.</summary>
public sealed class NaverBookSearch(string clientId, string clientSecret, HttpMessageHandler? handler = null) : HttpBookSearch(handler)
{
    public override string Name => "네이버 책 검색";

    public override async Task<IReadOnlyList<BookHit>> SearchAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret)) throw new BookSearchException("네이버 Client ID와 Secret을 설정에 넣으세요.");
        using var doc = await GetAsync($"https://openapi.naver.com/v1/search/book.json?display=20&query={Uri.EscapeDataString(query)}",
            [("X-Naver-Client-Id", clientId.Trim()), ("X-Naver-Client-Secret", clientSecret.Trim())], ct);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return [];
        return items.EnumerateArray().Select(d => new BookHit(BookText.Clean(Str(d, "title")), BookText.Clean(Str(d, "author")).Replace("^", ", "), "",
            BookText.Clean(Str(d, "publisher")), BookText.Date(Str(d, "pubdate")), BookText.Isbn13(Str(d, "isbn")), Str(d, "image"), BookText.Clean(Str(d, "description")), Name)).ToList();
    }
}

/// <summary>Google Books (키 없이도 되지만 공용 한도에 자주 걸립니다. 키를 넣으면 안정적).</summary>
public sealed class GoogleBookSearch(string? apiKey = null, HttpMessageHandler? handler = null) : HttpBookSearch(handler)
{
    public override string Name => "Google Books";

    public override async Task<IReadOnlyList<BookHit>> SearchAsync(string query, CancellationToken ct)
    {
        string key = string.IsNullOrWhiteSpace(apiKey) ? "" : "&key=" + Uri.EscapeDataString(apiKey.Trim());
        using var doc = await GetAsync($"https://www.googleapis.com/books/v1/volumes?maxResults=20&printType=books&q={Uri.EscapeDataString(query)}{key}", [], ct);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return [];
        return items.EnumerateArray().Select(item =>
        {
            var v = item.TryGetProperty("volumeInfo", out var vi) ? vi : default;
            if (v.ValueKind != JsonValueKind.Object) return null;
            string isbn = v.TryGetProperty("industryIdentifiers", out var ids) && ids.ValueKind == JsonValueKind.Array
                ? BookText.Isbn13(string.Join(" ", ids.EnumerateArray().Select(i => Str(i, "identifier")))) : "";
            string cover = v.TryGetProperty("imageLinks", out var img) ? Str(img, "thumbnail") : "";
            string title = Str(v, "title") + (Str(v, "subtitle") is { Length: > 0 } st ? " : " + st : "");
            return new BookHit(BookText.Clean(title), Join(v, "authors"), "", Str(v, "publisher"), BookText.Date(Str(v, "publishedDate")), isbn,
                cover.Replace("http://", "https://"), BookText.Clean(Str(v, "description")), Name);
        }).OfType<BookHit>().ToList();
    }
}

/// <summary>Saves a cover picture for a book in the user's data folder (covers/…). Only web pictures, at most 5 MB.</summary>
public static class CoverStore
{
    public const long MaxBytes = 5 * 1024 * 1024;

    public static async Task<string> DownloadAsync(string url, string coversDir, string bookId, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new BookSearchException("표지 주소가 올바르지 않습니다.");
        using var http = new HttpClient(handler ?? new SocketsHttpHandler { MaxAutomaticRedirections = 3 }, true) { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("KnowledgeBook/1.0");
        using var resp = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode) throw new BookSearchException($"표지를 받지 못했습니다 (HTTP {(int)resp.StatusCode}).");
        string type = resp.Content.Headers.ContentType?.MediaType ?? "";
        if (!type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) throw new BookSearchException("표지 주소가 그림이 아닙니다.");
        if (resp.Content.Headers.ContentLength > MaxBytes) throw new BookSearchException("표지 그림이 너무 큽니다.");
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length > MaxBytes) throw new BookSearchException("표지 그림이 너무 큽니다.");
        string ext = type.Contains("png") ? ".png" : type.Contains("gif") ? ".gif" : type.Contains("webp") ? ".webp" : ".jpg";
        return Save(bytes, ext, coversDir, bookId);
    }

    public static string CopyFile(string path, string coversDir, string bookId)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new BookSearchException("파일이 없습니다.");
        if (info.Length > MaxBytes * 4) throw new BookSearchException("그림이 너무 큽니다 (최대 20MB).");
        return Save(File.ReadAllBytes(path), info.Extension.ToLowerInvariant() is { Length: > 0 } e ? e : ".jpg", coversDir, bookId);
    }

    /// <summary>Returns the path relative to the data folder ("covers/ID.jpg") so the database and its copies stay portable.</summary>
    private static string Save(byte[] bytes, string ext, string coversDir, string bookId)
    {
        Directory.CreateDirectory(coversDir);
        foreach (var old in Directory.GetFiles(coversDir, bookId + ".*")) File.Delete(old);
        File.WriteAllBytes(Path.Combine(coversDir, bookId + ext), bytes);
        return "covers/" + bookId + ext;
    }
}
