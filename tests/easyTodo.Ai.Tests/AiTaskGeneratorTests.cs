using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using easyTodo.App.Ai;
using easyTodo.Core;
using easyTodo.Core.Storage;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class AiTaskGeneratorTests
{
    [Fact]
    public async Task Real_request_uses_configured_model_level_and_encrypted_key()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-request-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var configPath = Path.Combine(dir, "providers.json");
            File.WriteAllText(configPath, $$"""
                {
                  "activeVendorId": "a",
                  "vendors": [{
                    "id": "a",
                    "baseUrl": "http://127.0.0.1:{{port}}/v1",
                    "apiKey": "sk-integration",
                    "defaultModelId": "configured-model",
                    "staticParams": [{ "key": "temperature", "value": 0.7 }],
                    "models": [{
                      "id": "configured-model",
                      "staticParams": [{ "key": "temperature", "value": 0.2 }],
                      "activeLevelId": "high",
                      "ladder": {
                        "path": "reasoning_effort",
                        "levels": [{ "id": "high", "value": "high" }]
                      },
                      "fallback": { "top_p": 0.9 }
                    }]
                  }]
                }
                """);
            var masterKey = new byte[32];
            var config = new AiConfigFileService(configPath, _ => masterKey);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);
            string? notification = null;
            generator.Notify += message => notification = message;

            var capture = CaptureRequestAsync(listener);
            var result = await generator.GenerateAsync("创建一条集成测试任务");
            result.ShouldBe(FallbackLevel.Ai, notification ?? "AI 请求未发出");
            var request = await capture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            request.Path.ShouldBe("/v1/chat/completions");
            request.Authorization.ShouldBe("Bearer sk-integration");
            request.Body["model"]!.GetValue<string>().ShouldBe("configured-model");
            request.Body["temperature"]!.GetValue<double>().ShouldBe(0.2);
            request.Body["reasoning_effort"]!.GetValue<string>().ShouldBe("high");
            request.Body["top_p"]!.GetValue<double>().ShouldBe(0.9);
            request.Body["stream"]!.GetValue<bool>().ShouldBeFalse();
            request.Body["messages"].ShouldNotBeNull();
            File.ReadAllText(configPath).ShouldNotContain("sk-integration");
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task<(string Path, string Authorization, JsonObject Body)> CaptureRequestAsync(TcpListener listener)
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        var headers = new List<byte>();
        var one = new byte[1];
        while (headers.Count < 64 * 1024)
        {
            if (await stream.ReadAsync(one) == 0) throw new IOException("客户端在请求头结束前断开");
            headers.Add(one[0]);
            if (headers.Count >= 4 && Encoding.ASCII.GetString(headers.TakeLast(4).ToArray()) == "\r\n\r\n")
                break;
        }

        var headerText = Encoding.ASCII.GetString(headers.ToArray());
        var lines = headerText.Split("\r\n");
        var path = lines[0].Split(' ')[1];
        var authorization = lines.Single(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
            .Split(':', 2)[1].Trim();
        var contentLength = int.Parse(lines.Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            .Split(':', 2)[1].Trim());
        var bodyBytes = new byte[contentLength];
        var offset = 0;
        while (offset < bodyBytes.Length)
        {
            var read = await stream.ReadAsync(bodyBytes.AsMemory(offset));
            if (read == 0) throw new IOException("客户端在请求体结束前断开");
            offset += read;
        }

        const string response = """{"choices":[{"message":{"content":"{\"tasks\":[{\"title\":\"AI 任务\"}]}"}}]}""";
        var responseBytes = Encoding.UTF8.GetBytes(response);
        var responseHeaders = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {responseBytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(responseHeaders);
        await stream.WriteAsync(responseBytes);
        await stream.FlushAsync();

        return (path, authorization, JsonNode.Parse(Encoding.UTF8.GetString(bodyBytes))!.AsObject());
    }
}
