using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace easyTodo.App.Ai;

public sealed record AiModelListResult(bool Success, IReadOnlyList<string> Models, string Message);

public sealed class AiModelListClient
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private readonly HttpClient _http;

    public AiModelListClient(HttpClient? http = null)
    {
        _http = http ?? new HttpClient();
    }

    public async Task<AiModelListResult> TestConnectionAsync(ProviderConfig provider, string? apiKey, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(provider.BaseUrl.Trim(), UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("http" or "https"))
        {
            return new AiModelListResult(false, [], "Base URL 必须是完整的 http/https 地址");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        var modelsUri = new UriBuilder(baseUri)
        {
            Path = baseUri.AbsolutePath.TrimEnd('/') + "/models",
            Query = "",
            Fragment = "",
        }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Get, modelsUri);

        try
        {
            if (provider.Auth.Type == "bearer" && !string.IsNullOrEmpty(apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            else if (provider.Auth.Type == "x-api-key" && !string.IsNullOrEmpty(apiKey))
                request.Headers.Add(provider.Auth.HeaderName ?? "x-api-key", apiKey);

            using var response = await _http.SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new AiModelListResult(true, [], "连接成功；端点可达，但不提供模型列表");
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new AiModelListResult(false, [], $"连接失败：HTTP {(int)response.StatusCode}，请检查 API Key 与鉴权类型");
            if (!response.IsSuccessStatusCode)
                return new AiModelListResult(false, [], $"连接失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            return new AiModelListResult(true, [], "连接成功，API Key 已通过鉴权");
        }
        catch (OperationCanceledException)
        {
            return new AiModelListResult(false, [], cancellationToken.IsCancellationRequested ? "连接测试已取消" : "连接测试超时（15 秒）");
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or FormatException)
        {
            return new AiModelListResult(false, [], $"连接失败：{ex.Message}");
        }
    }

    public async Task<AiModelListResult> FetchAsync(ProviderConfig provider, string? apiKey, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(provider.BaseUrl.Trim(), UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("http" or "https"))
        {
            return new AiModelListResult(false, [], "Base URL 必须是完整的 http/https 地址");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        var modelsUri = new UriBuilder(baseUri)
        {
            Path = baseUri.AbsolutePath.TrimEnd('/') + "/models",
            Query = "",
            Fragment = "",
        }.Uri;
        using var request = new HttpRequestMessage(HttpMethod.Get, modelsUri);

        try
        {
            if (provider.Auth.Type == "bearer" && !string.IsNullOrEmpty(apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            else if (provider.Auth.Type == "x-api-key" && !string.IsNullOrEmpty(apiKey))
                request.Headers.Add(provider.Auth.HeaderName ?? "x-api-key", apiKey);

            using var response = await _http.SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new AiModelListResult(false, [], "该端点可达，但不提供模型列表，请手动填写模型 ID");
            if (!response.IsSuccessStatusCode)
                return new AiModelListResult(false, [], $"模型列表获取失败：HTTP {(int)response.StatusCode} {response.ReasonPhrase}");

            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            var data = JsonNode.Parse(text)?["data"] as JsonArray;
            if (data is null)
                return new AiModelListResult(false, [], "模型列表响应缺少 data 数组");

            var models = data.OfType<JsonObject>()
                .Select(item => item["id"] is JsonValue value && value.TryGetValue<string>(out var id) ? id : null)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new AiModelListResult(true, models, models.Length == 0 ? "端点未返回模型" : $"获取到 {models.Length} 个模型");
        }
        catch (OperationCanceledException)
        {
            return new AiModelListResult(false, [], cancellationToken.IsCancellationRequested ? "模型列表获取已取消" : "模型列表获取超时（15 秒）");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or FormatException)
        {
            return new AiModelListResult(false, [], $"模型列表获取失败：{ex.Message}");
        }
    }
}
