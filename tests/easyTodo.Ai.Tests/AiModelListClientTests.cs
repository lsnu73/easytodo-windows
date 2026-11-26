using System.Net;
using easyTodo.App.Ai;
using Shouldly;
using Xunit;

namespace easyTodo.Ai.Tests;

public sealed class AiModelListClientTests
{
    [Fact]
    public async Task Models_endpoint_uses_bearer_auth_and_converges_ids()
    {
        Uri? requestedUri = null;
        string? authorization = null;
        var handler = new StubHandler(request =>
        {
            requestedUri = request.RequestUri;
            authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    { "data": [
                      { "id": "model-b" },
                      { "id": "model-a" },
                      { "id": "model-a" },
                      { "id": 42 },
                      { "name": "missing-id" }
                    ] }
                    """),
            };
        });
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);
        var provider = new ProviderConfig { Id = "a", BaseUrl = "https://example.test/v1/" };

        var result = await client.FetchAsync(provider, "sk-test");

        result.Success.ShouldBeTrue();
        result.Models.ShouldBe(["model-a", "model-b"]);
        requestedUri.ShouldBe(new Uri("https://example.test/v1/models"));
        authorization.ShouldBe("Bearer sk-test");
    }

    [Fact]
    public async Task Models_endpoint_supports_custom_api_key_header()
    {
        string? apiKey = null;
        var handler = new StubHandler(request =>
        {
            apiKey = request.Headers.GetValues("x-provider-key").Single();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"id":"m1"}]}""") };
        });
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);
        var provider = new ProviderConfig
        {
            Id = "a",
            BaseUrl = "https://example.test/v1",
            Auth = new ProviderAuthConfig { Type = "x-api-key", HeaderName = "x-provider-key" },
        };

        var result = await client.FetchAsync(provider, "secret");

        result.Success.ShouldBeTrue();
        apiKey.ShouldBe("secret");
    }

    [Fact]
    public async Task Missing_models_endpoint_returns_manual_entry_guidance()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);
        var provider = new ProviderConfig { Id = "a", BaseUrl = "https://example.test/v1" };

        var result = await client.FetchAsync(provider, null);

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("不提供模型列表");
    }

    [Fact]
    public async Task Connection_test_accepts_success_without_parsing_model_payload()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not-json"),
        });
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);

        var result = await client.TestConnectionAsync(new ProviderConfig { Id = "a", BaseUrl = "https://example.test/v1" }, "secret");

        result.Success.ShouldBeTrue();
        result.Message.ShouldContain("连接成功");
    }

    [Fact]
    public async Task Connection_test_treats_missing_models_endpoint_as_reachable()
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);

        var result = await client.TestConnectionAsync(new ProviderConfig { Id = "a", BaseUrl = "https://example.test/v1" }, "secret");

        result.Success.ShouldBeTrue();
        result.Message.ShouldContain("不提供模型列表");
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Connection_test_reports_authentication_failures(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => new HttpResponseMessage(status));
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);

        var result = await client.TestConnectionAsync(new ProviderConfig { Id = "a", BaseUrl = "https://example.test/v1" }, "wrong");

        result.Success.ShouldBeFalse();
        result.Message.ShouldContain("API Key");
    }

    [Fact]
    public async Task Invalid_base_url_does_not_send_request()
    {
        var called = false;
        var handler = new StubHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        var client = new AiModelListClient(http);
        var provider = new ProviderConfig { Id = "a", BaseUrl = "not-a-url" };

        var result = await client.FetchAsync(provider, null);

        result.Success.ShouldBeFalse();
        called.ShouldBeFalse();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
