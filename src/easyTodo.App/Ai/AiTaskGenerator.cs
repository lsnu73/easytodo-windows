using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using easyTodo.Core;
using easyTodo.Core.Models;
using easyTodo.Core.TimeParsing;

namespace easyTodo.App.Ai;

/// <summary>
/// AI 任务生成管线（开发文档 8.6）+ 降级链：
/// 1. 配置了密钥且厂商可用 → AI 拆解（可产出分步结构）
/// 2. 未配置密钥 / AI 失败 → 本地规则解析（第 6 章）拆出单条任务 + UI 提示
/// 3. 本地解析也未识别时间 → 创建无提醒任务，用户手动补时间
/// ? 传输层用 HttpClient 直连 OpenAI 兼容端点（完整控制请求体 = 受保护键 + ComposeUserLayer）。
///   用户已决定不引入 Microsoft.Extensions.AI；现有参数合并、备用模型与降级链继续由本项目维护。
/// </summary>
public sealed class AiTaskGenerator
{
    private readonly AiConfigFileService _config;
    private readonly TodoService _service;
    private readonly TimeProvider _clock;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public event Action<string>? Notify; // UI 轻提示（降级链第 2 级）

    public AiTaskGenerator(AiConfigFileService config, TodoService service, TimeProvider? clock = null)
    {
        _config = config;
        _service = service;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>生成入口：返回使用的降级级别（ai / local / bare）。</summary>
    public async Task<FallbackLevel> GenerateAsync(string userInput, string? details = null)
    {
        var provider = _config.ActiveProvider();
        if (provider is null)
            return await LocalFallbackAsync(userInput, details, "未配置 AI 厂商，已按本地解析创建");

        var apiKey = _config.TryGetApiKey(provider, out var keyError);
        if (apiKey is null)
            return await LocalFallbackAsync(userInput, details, $"AI 不可用（{keyError}），已按本地解析创建");

        try
        {
            var model = _config.DefaultModel(provider);
            if (model is null)
                return await LocalFallbackAsync(userInput, details, "AI 厂商尚未配置模型，已按本地解析创建");

            var (system, user) = PromptBuilder.Build(userInput, details, _clock.GetLocalNow());
            var (body, _) = RequestBodyComposer.ComposeRequest(provider, model, BuildTransportBody(model, system, user));

            using var response = await SendWithFormatFallbackAsync(provider, apiKey, body);
            var responseText = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}：{SummarizeError(responseText)}");

            var responseJson = JsonSerializer.Deserialize<JsonObject>(responseText);
            var content = responseJson?["choices"]?[0]?["message"]?["content"]?.ToString();
            if (content is null)
                return await LocalFallbackAsync(userInput, details, "AI 返回结构异常，已按本地解析创建");

            var created = await CreateFromAiJsonAsync(content, details, userInput);
            if (created == 0)
                return await LocalFallbackAsync(userInput, details, "AI 返回内容校验失败，已按本地解析创建");
            return FallbackLevel.Ai;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or FormatException)
        {
            return await LocalFallbackAsync(userInput, details, $"AI 请求失败（{ex.Message}），已按本地解析创建");
        }
    }

    private async Task<HttpResponseMessage> SendWithFormatFallbackAsync(ProviderConfig provider, string apiKey, JsonObject body)
    {
        var response = await SendChatAsync(provider, apiKey, body);
        if (!await RejectsResponseFormatAsync(response)) return response;

        response.Dispose();
        body["response_format"] = new JsonObject { ["type"] = "json_object" };
        response = await SendChatAsync(provider, apiKey, body);
        if (!await RejectsResponseFormatAsync(response)) return response;

        response.Dispose();
        body.Remove("response_format");
        return await SendChatAsync(provider, apiKey, body);
    }

    private async Task<HttpResponseMessage> SendChatAsync(ProviderConfig provider, string apiKey, JsonObject body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, provider.BaseUrl.TrimEnd('/') + "/chat/completions");
        if (provider.Auth.Type == "bearer")
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        else if (provider.Auth.Type == "x-api-key")
            request.Headers.Add(provider.Auth.HeaderName ?? "x-api-key", apiKey);

        request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return await _http.SendAsync(request);
    }

    private static async Task<bool> RejectsResponseFormatAsync(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.BadRequest) return false;
        var text = await response.Content.ReadAsStringAsync();
        return text.Contains("response_format", StringComparison.OrdinalIgnoreCase)
            || text.Contains("json_schema", StringComparison.OrdinalIgnoreCase);
    }

    private static string SummarizeError(string responseText)
    {
        string message;
        try
        {
            message = JsonNode.Parse(responseText)?["error"]?["message"]?.ToString() ?? responseText;
        }
        catch (JsonException)
        {
            message = responseText;
        }
        message = string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return message.Length <= 300 ? message : message[..300] + "…";
    }

    internal static JsonObject BuildTransportBody(AiModelConfig model, string system, string user) => new()
    {
        ["model"] = model.Id,
        ["messages"] = new JsonArray
        {
            new JsonObject { ["role"] = "system", ["content"] = system },
            new JsonObject { ["role"] = "user", ["content"] = user },
        },
        ["stream"] = false,
        ["response_format"] = new JsonObject
        {
            ["type"] = "json_schema",
            ["json_schema"] = new JsonObject
            {
                ["name"] = "easytodo_tasks",
                ["schema"] = JsonNode.Parse(PromptBuilder.StructuredOutputSchema),
            },
        },
    };

    /// <summary>TaskDraftValidator：title 必填 / dueAt 合法 ISO8601 / steps 一层嵌套；入库走统一写路径。</summary>
    private async Task<int> CreateFromAiJsonAsync(string content, string? details, string userInput)
    {
        // 模型可能包 ```json 围栏
        var trimmed = content.Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstLineEnd = trimmed.IndexOf('\n');
            var lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (firstLineEnd > 0 && lastFence > firstLineEnd)
                trimmed = trimmed[(firstLineEnd + 1)..lastFence].Trim();
        }

        var root = JsonNode.Parse(trimmed) as JsonObject;
        if (root?["tasks"] is not JsonArray tasks) return 0;

        var localParse = NaturalTimeParser.Parse(userInput, _clock.GetLocalNow());
        var count = 0;
        foreach (var t in tasks.OfType<JsonObject>())
        {
            var title = t["title"] is JsonValue tv && tv.TryGetValue<string>(out var titleStr) && !string.IsNullOrWhiteSpace(titleStr)
                ? titleStr.Trim()
                : null;
            if (title is null) continue; // title 必填，非法条目跳过

            DateTimeOffset? dueAt = null;
            if (t["dueAt"] is JsonValue dv && dv.TryGetValue<string>(out var dueStr)
                && DateTimeOffset.TryParse(dueStr, out var parsed))
                dueAt = parsed;
            dueAt = AiDueAtPolicy.Normalize(dueAt, localParse);

            var taskDetails = t["details"] is JsonValue nv && nv.TryGetValue<string>(out var detailsStr)
                ? detailsStr.Trim()
                : "";
            var task = await _service.AddAsync(title, dueAt,
                note: taskDetails.Length > 0 ? taskDetails : count == 0 ? details ?? "" : "");
            var recurrenceText = t["recurrence"] is JsonValue rv && rv.TryGetValue<string>(out var recurrenceValue)
                ? recurrenceValue
                : null;
            var recurrence = AiRecurrencePolicy.Resolve(recurrenceText, localParse.Recurrence);
            if (recurrence != RecurrenceRule.None)
                await _service.UpdateAsync(task.Id, item => item.Recurrence = recurrence);
            count++;

            if (t["steps"] is JsonArray steps)
            {
                foreach (var s in steps)
                {
                    var stepTitle = s?.ToString();
                    if (!string.IsNullOrWhiteSpace(stepTitle))
                        await _service.AddAsync(stepTitle.Trim(), null, task.Id, TaskKind.Step); // AI 只产一层步骤（7.1）
                }
            }
        }
        return count;
    }

    /// <summary>降级链第 2/3 级：本地规则解析单条任务。重复词自动设重复类型（2026-11-22，与列表加栏同映射）。</summary>
    private async Task<FallbackLevel> LocalFallbackAsync(string userInput, string? details, string message)
    {
        Notify?.Invoke(message);
        var parsed = NaturalTimeParser.Parse(userInput, _clock.GetLocalNow());
        var title = parsed.CleanedText.Length > 0 ? parsed.CleanedText : userInput.Trim();
        var task = await _service.AddAsync(title, parsed.Time, note: details ?? "");
        if (parsed.Recurrence != RecurrenceHint.None)
            await _service.UpdateAsync(task.Id, t => t.Recurrence = parsed.Recurrence.ToRule());
        if (parsed.Reminder is { } reminder)
            await _service.UpdateAsync(task.Id, t => t.Reminder = reminder.ToRule());
        return parsed.Time is null && parsed.Recurrence == RecurrenceHint.None ? FallbackLevel.Bare : FallbackLevel.Local;
    }
}

public enum FallbackLevel
{
    Ai,
    Local,
    Bare,
}
