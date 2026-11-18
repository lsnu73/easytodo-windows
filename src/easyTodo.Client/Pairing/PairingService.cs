using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using easyTodo.Core.Sync;

namespace easyTodo.Client.Pairing;

/// <summary>
/// 配对客户端（开发文档 12.2-3）：向主机 POST /api/v1/pair 提交 6 位配对码 → 换长期 Bearer token。
/// token 由调用方（App 层）写入 settings.json 并注入 SyncOptions.Token，之后所有请求自动携带。
/// </summary>
public static class PairingService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>配对：成功返回 token；配对码错误抛 InvalidOperationException。</summary>
    public static async Task<string> PairAsync(string hostUrl, string deviceId, string code, CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        var response = await http.PostAsJsonAsync(
            hostUrl.TrimEnd('/') + SyncRoutes.Pair,
            new PairRequest(deviceId, code), JsonOptions, ct);

        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            throw new InvalidOperationException("配对码不正确");

        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<PairResponse>(JsonOptions, ct);
        return result?.Token ?? throw new InvalidOperationException("主机未返回令牌");
    }
}
