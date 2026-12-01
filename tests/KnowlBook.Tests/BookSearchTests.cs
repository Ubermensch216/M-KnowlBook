using System.Net;
using KnowlBook.Books;

namespace KnowlBook.Tests;

public class BookSearchTests
{
    private sealed class Fake(string body, HttpStatusCode status = HttpStatusCode.OK, string type = "application/json") : HttpMessageHandler
    {
        public HttpRequestMessage? Last;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Last = request;
            var c = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(body));
            c.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return Task.FromResult(new HttpResponseMessage(status) { Content = c });
        }
    }

    [Fact]
    public async Task Kakao_results_are_read_with_the_key_in_the_header()
    {
        var fake = new Fake("""
            {"documents":[{"authors":["이재석"],"contents":"집중력에 대한 책","datetime":"2026-01-05T00:00:00.000+09:00","isbn":"8936434120 9788936434120",
              "publisher":"어떤출판사","thumbnail":"https://search1.kakaocdn.net/thumb/x.jpg","title":"어텐션","translators":["옮긴이"]}],"meta":{"total_count":1}}
            """);
        using var s = new KakaoBookSearch("KEY123", fake);
        var hits = await s.SearchAsync("어텐션", default);
        var h = Assert.Single(hits);
        Assert.Equal(("어텐션", "이재석", "옮긴이", "어떤출판사", "2026-01-05", "9788936434120"), (h.Title, h.Authors, h.Translators, h.Publisher, h.PubDate, h.Isbn13));
        Assert.Equal("KakaoAK KEY123", fake.Last!.Headers.GetValues("Authorization").Single());
        Assert.Contains("query=%EC%96%B4", fake.Last.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Naver_results_lose_their_highlight_tags()
    {
        var fake = new Fake("""
            {"items":[{"title":"<b>시토피아</b> : 최소한의 AI 지식","author":"김가^이나","publisher":"출판사","pubdate":"20251110","isbn":"9791100000001","image":"https://shopping-phinf.pstatic.net/x.jpg","description":"설명 &amp; 요약"}]}
            """);
        using var s = new NaverBookSearch("id", "secret", fake);
        var h = Assert.Single(await s.SearchAsync("시토피아", default));
        Assert.Equal(("시토피아 : 최소한의 AI 지식", "김가, 이나", "2025-11-10", "설명 & 요약"), (h.Title, h.Authors, h.PubDate, h.Description));
        Assert.Equal("id", fake.Last!.Headers.GetValues("X-Naver-Client-Id").Single());
    }

    [Fact]
    public async Task Google_results_take_isbn13_and_https_cover()
    {
        var fake = new Fake("""
            {"items":[{"volumeInfo":{"title":"트렌드 코리아 2027","authors":["김난도"],"publisher":"미래의창","publishedDate":"2026-10",
              "industryIdentifiers":[{"type":"ISBN_10","identifier":"8959897000"},{"type":"ISBN_13","identifier":"9788959897001"}],"imageLinks":{"thumbnail":"http://books.google.com/x"}}}]}
            """);
        using var s = new GoogleBookSearch(null, fake);
        var h = Assert.Single(await s.SearchAsync("트렌드 코리아", default));
        Assert.Equal(("9788959897001", "https://books.google.com/x", "2026-10"), (h.Isbn13, h.CoverUrl, h.PubDate));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "인증키")]
    [InlineData(HttpStatusCode.TooManyRequests, "한도")]
    public async Task Errors_are_explained(HttpStatusCode status, string word)
    {
        using var s = new KakaoBookSearch("bad", new Fake("{}", status));
        var ex = await Assert.ThrowsAsync<BookSearchException>(() => s.SearchAsync("책", default));
        Assert.Contains(word, ex.Message);
    }

    [Fact]
    public async Task No_key_no_call()
    {
        var fake = new Fake("{}");
        using var s = new KakaoBookSearch("", fake);
        await Assert.ThrowsAsync<BookSearchException>(() => s.SearchAsync("책", default));
        Assert.Null(fake.Last);
    }

    [Theory]
    [InlineData("8936434120 9788936434120", "9788936434120")]
    [InlineData("89-364-3412-0", "9788936434120")]
    [InlineData("", "")]
    public void Isbn13_is_normalized(string raw, string expected) => Assert.Equal(expected, BookText.Isbn13(raw));

    [Fact]
    public async Task Covers_are_saved_under_the_data_folder_and_only_pictures()
    {
        string dir = Path.Combine(Path.GetTempPath(), "kb-cover-" + Guid.NewGuid().ToString("N"));
        try
        {
            string rel = await CoverStore.DownloadAsync("https://example.test/c.jpg", dir, "book1", new Fake("JPEGDATA", HttpStatusCode.OK, "image/jpeg"));
            Assert.Equal("covers/book1.jpg", rel);
            Assert.True(File.Exists(Path.Combine(dir, "book1.jpg")));
            await Assert.ThrowsAsync<BookSearchException>(() => CoverStore.DownloadAsync("https://example.test/c", dir, "book2", new Fake("<html>", HttpStatusCode.OK, "text/html")));
            await Assert.ThrowsAsync<BookSearchException>(() => CoverStore.DownloadAsync("file:///c:/windows/x.jpg", dir, "book3"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
