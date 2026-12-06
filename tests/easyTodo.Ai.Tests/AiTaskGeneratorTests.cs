using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using easyTodo.App.Ai;
using easyTodo.Core;
using easyTodo.Core.Models;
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
                      }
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
            var result = await generator.GenerateAsync("创建一条集成测试任务", "这是任务细节");
            result.ShouldBe(FallbackLevel.Ai, notification ?? "AI 请求未发出");
            var request = await capture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            request.Path.ShouldBe("/v1/chat/completions");
            request.Authorization.ShouldBe("Bearer sk-integration");
            request.Body["model"]!.GetValue<string>().ShouldBe("configured-model");
            request.Body["temperature"]!.GetValue<double>().ShouldBe(0.2);
            request.Body["reasoning_effort"]!.GetValue<string>().ShouldBe("high");
            request.Body["stream"]!.GetValue<bool>().ShouldBeFalse();
            request.Body["messages"].ShouldNotBeNull();
            request.Body["messages"]![1]!["content"]!.GetValue<string>().ShouldContain("这是任务细节");
            File.ReadAllText(configPath).ShouldNotContain("sk-integration");
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Model_without_thinking_ladder_still_uses_ai()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-no-thinking-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-no-thinking",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);

            var capture = CaptureRequestAsync(listener);
            var result = await generator.GenerateAsync("创建一条无思考强度配置的任务");

            result.ShouldBe(FallbackLevel.Ai);
            var request = await capture.WaitAsync(TimeSpan.FromSeconds(5));
            request.Body["model"]!.GetValue<string>().ShouldBe("plain-model");
            request.Body["reasoning_effort"].ShouldBeNull();
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Unsupported_json_schema_falls_back_to_json_object()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-format-fallback-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-format-fallback",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);

            var firstCapture = CaptureRequestAsync(listener,
                """{"error":{"message":"This response_format type is unavailable now"}}""", "400 Bad Request");
            var generateTask = generator.GenerateAsync("创建一条格式兼容测试任务");
            var first = await firstCapture.WaitAsync(TimeSpan.FromSeconds(5));
            var secondCapture = CaptureRequestAsync(listener);
            var result = await generateTask.WaitAsync(TimeSpan.FromSeconds(5));
            var second = await secondCapture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            first.Body["response_format"]!["type"]!.GetValue<string>().ShouldBe("json_schema");
            second.Body["response_format"]!["type"]!.GetValue<string>().ShouldBe("json_object");
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Unsupported_json_object_falls_back_to_unformatted_request()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-no-format-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-no-format",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);

            var firstCapture = CaptureRequestAsync(listener,
                """{"error":{"message":"response_format json_schema is unavailable"}}""", "400 Bad Request");
            var generateTask = generator.GenerateAsync("创建一条无格式兼容测试任务");
            await firstCapture.WaitAsync(TimeSpan.FromSeconds(5));
            var secondCapture = CaptureRequestAsync(listener,
                """{"error":{"message":"response_format json_object is unavailable"}}""", "400 Bad Request");
            await secondCapture.WaitAsync(TimeSpan.FromSeconds(5));
            var thirdCapture = CaptureRequestAsync(listener);
            var result = await generateTask.WaitAsync(TimeSpan.FromSeconds(5));
            var third = await thirdCapture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            third.Body["response_format"].ShouldBeNull();
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Api_error_message_is_reported_before_local_fallback()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-error-message-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-invalid",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);
            string? notification = null;
            generator.Notify += message => notification = message;

            var capture = CaptureRequestAsync(listener,
                """{"error":{"message":"API Key 无效"}}""", "401 Unauthorized");
            var result = await generator.GenerateAsync("创建一条错误提示测试任务");
            await capture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Bare);
            notification.ShouldNotBeNull();
            notification.ShouldContain("API Key 无效");
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Ai_generated_details_are_saved_for_each_task()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-details-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-details",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var aiContent = new JsonObject
            {
                ["tasks"] = new JsonArray(
                    new JsonObject
                    {
                        ["title"] = "准备分享会材料",
                        ["details"] = "地点：会议室\n事件：准备分享会\n注意事项：提前核对资料\n原文依据：\n“会议室” → 地点",
                    },
                    new JsonObject
                    {
                        ["title"] = "整理参考资料",
                        ["details"] = "地点：未提及\n事件：整理参考资料\n注意事项：标注来源\n原文依据：\n“整理参考资料” → 事件",
                    }),
            }.ToJsonString();
            var response = new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["content"] = aiContent },
                }),
            }.ToJsonString();
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);

            var capture = CaptureRequestAsync(listener, response);
            var result = await generator.GenerateAsync("准备分享会", "在会议室准备分享会材料，提前核对资料");
            var request = await capture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            request.Body["messages"]![0]!["content"]!.GetValue<string>().ShouldContain("原文依据");
            var tasks = todos.All().OrderBy(task => task.Title).ToArray();
            tasks.Length.ShouldBe(2);
            tasks.Single(task => task.Title == "准备分享会材料").Note.ShouldContain("“会议室” → 地点");
            tasks.Single(task => task.Title == "整理参考资料").Note.ShouldContain("“整理参考资料” → 事件");
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Ai_generated_sequential_tasks_write_prerequisite_chain()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-prerequisite-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-chain",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var aiContent = new JsonObject
            {
                ["tasks"] = new JsonArray(
                    new JsonObject
                    {
                        ["title"] = "到工商银行更换手机号",
                        ["details"] = "事件：到工商银行更换手机号",
                    },
                    new JsonObject
                    {
                        ["title"] = "到建设银行更换手机号",
                        ["details"] = "事件：到建设银行更换手机号",
                        ["prerequisiteIndexes"] = new JsonArray(JsonValue.Create(0), JsonValue.Create(2)),
                    },
                    new JsonObject
                    {
                        ["title"] = "到邮政银行更换手机号",
                        ["details"] = "事件：到邮政银行更换手机号",
                        ["prerequisiteIndexes"] = new JsonArray(JsonValue.Create(1), JsonValue.Create(99)),
                    },
                    new JsonObject
                    {
                        ["title"] = "骑自行车",
                        ["details"] = "事件：骑自行车",
                        ["prerequisiteIndexes"] = new JsonArray(JsonValue.Create(1), JsonValue.Create(2)),
                    }),
            }.ToJsonString();
            var response = new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["content"] = aiContent },
                }),
            }.ToJsonString();
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);

            var capture = CaptureRequestAsync(listener, response);
            var result = await generator.GenerateAsync("先去工商银行更换手机号，然后去建设银行，再去邮政银行，最后骑自行车");
            await capture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            var tasks = todos.All().ToArray();
            tasks.Length.ShouldBe(4);
            var industrial = tasks.Single(task => task.Title == "到工商银行更换手机号");
            var construction = tasks.Single(task => task.Title == "到建设银行更换手机号");
            var postal = tasks.Single(task => task.Title == "到邮政银行更换手机号");
            var bike = tasks.Single(task => task.Title == "骑自行车");

            industrial.PrerequisiteIds.ShouldBeEmpty();
            construction.PrerequisiteIds.ToArray().ShouldBe(new[] { industrial.Id });
            postal.PrerequisiteIds.ToArray().ShouldBe(new[] { construction.Id });
            bike.PrerequisiteIds.ToArray().ShouldBe(new[] { construction.Id, postal.Id });
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Local_fallback_preserves_details_and_reminder()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-local-note-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var config = new AiConfigFileService(Path.Combine(dir, "providers.json"), _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);

            var result = await generator.GenerateAsync("明天下午3点开会 提前15分钟", "先写大纲，再整理参考资料");

            result.ShouldBe(FallbackLevel.Local);
            var task = todos.All().Single();
            task.Note.ShouldBe("先写大纲，再整理参考资料");
            task.Reminder.ShouldNotBeNull();
            task.Reminder!.Mode.ShouldBe(ReminderMode.Custom);
            task.Reminder.CustomOffset.ShouldBe(TimeSpan.FromMinutes(15));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Ai_response_without_recurrence_uses_local_word_and_default_nine()
    {
        var dir = Path.Combine(Path.GetTempPath(), "easyTodo-ai-recurrence-tests", Guid.NewGuid().ToString("N"));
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
                    "apiKey": "sk-recurrence",
                    "defaultModelId": "plain-model",
                    "models": [{ "id": "plain-model" }]
                  }]
                }
                """);
            var config = new AiConfigFileService(configPath, _ => new byte[32]);
            config.Load();
            var todos = new TodoService(new JsonFileStore(Path.Combine(dir, "tasks.json")), deviceId: "ai-test");
            var generator = new AiTaskGenerator(config, todos);
            var aiContent = """
                {"tasks":[{"title":"完成建设银行任务中心任务","details":"【时间】每月1号\n原文依据：每月1号完成建设银行任务中心每月任务","dueAt":"2027-01-01T00:00:00+08:00"}]}
                """;
            var response = new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["content"] = aiContent },
                }),
            }.ToJsonString();

            var capture = CaptureRequestAsync(listener, response);
            var result = await generator.GenerateAsync("每月1号完成建设银行任务中心每月任务");
            await capture.WaitAsync(TimeSpan.FromSeconds(5));

            result.ShouldBe(FallbackLevel.Ai);
            var task = todos.All().Single();
            task.Recurrence.ShouldBe(RecurrenceRule.Monthly);
            task.DueAt.ShouldBe(new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.FromHours(8)));
        }
        finally
        {
            listener.Stop();
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    private static async Task<(string Path, string Authorization, JsonObject Body)> CaptureRequestAsync(
        TcpListener listener,
        string response = """{"choices":[{"message":{"content":"{\"tasks\":[{\"title\":\"AI 任务\"}]}"}}]}""",
        string status = "200 OK")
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

        var responseBytes = Encoding.UTF8.GetBytes(response);
        var responseHeaders = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {responseBytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(responseHeaders);
        await stream.WriteAsync(responseBytes);
        await stream.FlushAsync();

        return (path, authorization, JsonNode.Parse(Encoding.UTF8.GetString(bodyBytes))!.AsObject());
    }
}
