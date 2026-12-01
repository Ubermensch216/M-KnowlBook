using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using KnowlBook.Data;

namespace KnowlBook.Ai;

public enum AiFailure { NotConfigured, Unreachable, Timeout, Http, BadResponse, TooLarge, Redirected }

/// <summary>Anything that goes wrong talking to the model. The message is for the user and never contains card text.</summary>
public sealed class AiException(AiFailure kind, string message) : Exception(message)
{
    public AiFailure Kind { get; } = kind;
}

/// <summary>
/// Where the app may send card text: this computer only (D5). Unlike M-DeskCal there is no switch for a remote address, so a setting,
/// a file or a bug cannot make card text leave the PC (M3 완료 조건: 127.0.0.1이 아닌 주소로 나가는 AI 요청 0건).
/// </summary>
public static class EndpointPolicy
{
    public static bool TryParse(string? text, out Uri? uri, out string? error)
    {
        uri = null; error = null;
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var u)) { error = "주소 형식이 올바르지 않습니다. 예: http://127.0.0.1:11434"; return false; }
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) { error = "주소는 http:// 또는 https:// 로 시작해야 합니다."; return false; }
        if (!string.IsNullOrEmpty(u.UserInfo) || !string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment)) { error = "주소에 사용자 정보나 ?, # 부분을 넣을 수 없습니다."; return false; }
        if (!u.IsLoopback) { error = "이 컴퓨터(127.0.0.1, localhost)의 주소만 쓸 수 있습니다. 카드 내용은 PC 밖으로 나가지 않습니다."; return false; }
        uri = new UriBuilder(u) { Path = u.AbsolutePath.TrimEnd('/') + "/" }.Uri;
        return true;
    }
}

public sealed record AiSettings(bool Enabled, string Endpoint, string Model, string EmbedModel, int TimeoutSeconds)
{
    public const string DefaultEndpoint = "http://127.0.0.1:11434", DefaultModel = "gemma4:e2b", AlternativeModel = "qwen3.5:4b", DefaultEmbed = "bge-m3";
    public static readonly AiSettings Default = new(true, DefaultEndpoint, DefaultModel, DefaultEmbed, 120);

    public static AiSettings Load(Db db) => new(
        (db.Meta("ai.enabled") ?? "1") == "1", db.Meta("ai.endpoint") ?? DefaultEndpoint, db.Meta("ai.model") ?? DefaultModel,
        db.Meta("ai.embed_model") ?? DefaultEmbed, int.TryParse(db.Meta("ai.timeout"), out int t) ? Math.Clamp(t, 5, 600) : 120);

    public void Save(Db db)
    {
        db.SetMeta("ai.enabled", Enabled ? "1" : "0");
        db.SetMeta("ai.endpoint", Endpoint.Trim());
        db.SetMeta("ai.model", Model.Trim());
        db.SetMeta("ai.embed_model", EmbedModel.Trim());
        db.SetMeta("ai.timeout", TimeoutSeconds.ToString());
    }
}

public sealed record ChatMessage(string Role, string Content);

public interface ILocalAi
{
    string Model { get; }
    string EmbedModel { get; }
    /// <summary>One structured answer (JSON matching <paramref name="schema"/>), temperature 0, thinking off.</summary>
    Task<JsonObject> ChatJsonAsync(IReadOnlyList<ChatMessage> messages, JsonObject schema, int maxTokens, CancellationToken ct);
    /// <summary>Unit-length vectors, one per text.</summary>
    Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct);
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct);
    /// <summary>Asks the server to drop the model from memory (keep_alive 0), so a 16 GB PC is not held up.</summary>
    Task UnloadAsync(CancellationToken ct);
}

/// <summary>Ollama's own API. One HTTP client that never follows redirects, a time limit, a size limit and plain error messages.</summary>
public sealed class OllamaClient : ILocalAi, IDisposable
{
    public const int MaxResponseBytes = 4 * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly TimeSpan _timeout;
    public string Model { get; }
    public string EmbedModel { get; }

    public OllamaClient(AiSettings s, HttpMessageHandler? handler = null)
    {
        if (!EndpointPolicy.TryParse(s.Endpoint, out var uri, out var error)) throw new AiException(AiFailure.NotConfigured, error!);
        _base = uri!;
        _timeout = TimeSpan.FromSeconds(s.TimeoutSeconds);
        Model = s.Model.Trim();
        EmbedModel = s.EmbedModel.Trim();
        handler ??= new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) };
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("KnowlBook-AI/1.0");
    }

    private async Task<JsonObject> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken ct)
    {
        var url = new Uri(_base, path);
        if (!url.IsLoopback) throw new AiException(AiFailure.NotConfigured, "이 컴퓨터가 아닌 주소로는 보내지 않습니다.");     // belt and braces
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);
        try
        {
            using var req = new HttpRequestMessage(method, url);
            if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            int status = (int)resp.StatusCode;
            if (status is >= 300 and < 400) throw new AiException(AiFailure.Redirected, "서버가 다른 주소로 보내려 해서 중단했습니다.");
            if (resp.Content.Headers.ContentLength > MaxResponseBytes) throw new AiException(AiFailure.TooLarge, "AI 서버의 응답이 너무 큽니다.");
            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, cts.Token)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxResponseBytes) throw new AiException(AiFailure.TooLarge, "AI 서버의 응답이 너무 큽니다.");
            }
            if (status is < 200 or >= 300) throw new AiException(AiFailure.Http, $"AI 서버가 오류로 응답했습니다 (HTTP {status}). 모델 이름을 확인하세요.");
            try { return JsonNode.Parse(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length)) as JsonObject ?? throw new FormatException(); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException or ArgumentException)
            { throw new AiException(AiFailure.BadResponse, "AI 서버의 응답을 읽을 수 없습니다."); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new AiException(AiFailure.Timeout, $"AI 서버가 {(int)_timeout.TotalSeconds}초 안에 응답하지 않았습니다."); }
        catch (HttpRequestException)
        { throw new AiException(AiFailure.Unreachable, "AI 서버에 연결할 수 없습니다. Ollama가 켜져 있는지 확인하세요."); }
    }

    public async Task<JsonObject> ChatJsonAsync(IReadOnlyList<ChatMessage> messages, JsonObject schema, int maxTokens, CancellationToken ct)
    {
        if (Model.Length == 0) throw new AiException(AiFailure.NotConfigured, "사용할 모델을 고르세요 (설정 > AI).");
        var body = new JsonObject
        {
            ["model"] = Model, ["stream"] = false, ["think"] = false, ["format"] = schema.DeepClone(),
            ["options"] = new JsonObject { ["temperature"] = 0, ["num_predict"] = maxTokens },
            ["messages"] = new JsonArray(messages.Select(m => (JsonNode)new JsonObject { ["role"] = m.Role, ["content"] = m.Content }).ToArray()),
        };
        var json = await SendAsync(HttpMethod.Post, "api/chat", body, ct);
        string? content = (json["message"]?["content"] as JsonValue)?.GetValue<string>();
        try { return JsonNode.Parse(content ?? "") as JsonObject ?? throw new FormatException(); }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException) { throw new AiException(AiFailure.BadResponse, "모델의 답이 약속한 형식이 아닙니다."); }
    }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts.Count == 0) return [];
        if (EmbedModel.Length == 0) throw new AiException(AiFailure.NotConfigured, "임베딩 모델을 고르세요 (설정 > AI).");
        var body = new JsonObject { ["model"] = EmbedModel, ["input"] = new JsonArray(texts.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()), ["truncate"] = true };
        var json = await SendAsync(HttpMethod.Post, "api/embed", body, ct);
        var arr = json["embeddings"] as JsonArray ?? throw new AiException(AiFailure.BadResponse, "AI 서버의 응답에 임베딩이 없습니다.");
        if (arr.Count != texts.Count) throw new AiException(AiFailure.BadResponse, "요청한 개수만큼의 임베딩이 오지 않았습니다.");
        return arr.Select(e => Normalize((e as JsonArray ?? throw new AiException(AiFailure.BadResponse, "임베딩을 읽을 수 없습니다."))
            .Select(x => (float)x!.GetValue<double>()).ToArray())).ToList();
    }

    public static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (float x in v)
        {
            if (!float.IsFinite(x)) throw new AiException(AiFailure.BadResponse, "임베딩에 올바르지 않은 숫자가 있습니다.");
            sum += (double)x * x;
        }
        if (sum <= 0) throw new AiException(AiFailure.BadResponse, "임베딩이 모두 0입니다.");
        float inv = (float)(1 / Math.Sqrt(sum));
        return v.Select(x => x * inv).ToArray();
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Get, "api/tags", null, ct);
        return (json["models"] as JsonArray)?.Select(m => m?["name"]?.GetValue<string>()).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList() ?? [];
    }

    public async Task UnloadAsync(CancellationToken ct)
    {
        if (Model.Length > 0) await SendAsync(HttpMethod.Post, "api/generate", new JsonObject { ["model"] = Model, ["keep_alive"] = 0 }, ct);
    }

    public void Dispose() => _http.Dispose();
}
