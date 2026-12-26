using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Banguela.Api.Tests;

public sealed class ChatContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public ChatContractTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Health_returns_only_the_public_service_metadata()
    {
        using var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.Equal(3, root.EnumerateObject().Count());
        Assert.Equal("ok", root.GetProperty("status").GetString());
        Assert.Equal("banguela-api", root.GetProperty("service").GetString());
        Assert.Equal("1.0.0", root.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Chat_returns_the_versioned_response_shape()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId = "anonymous-session",
            message = "oi",
            locale = "pt-BR",
            context = new { section = "projetos", projectId = "fintrack", path = "/", referrer = "direct" }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("reply").GetString()));
        Assert.Equal(JsonValueKind.Array, root.GetProperty("suggestions").ValueKind);
        Assert.Equal("none", root.GetProperty("action").GetProperty("type").GetString());
        Assert.Equal("idle", root.GetProperty("mood").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("game").ValueKind);
    }

    [Theory]
    [InlineData("", "oi")]
    [InlineData("anonymous-session", "")]
    public async Task Chat_rejects_missing_required_values(string sessionId, string message)
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new { sessionId, message });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_rejects_messages_longer_than_the_contract_limit()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId = "anonymous-session",
            message = new string('a', 501)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_rejects_session_ids_longer_than_the_contract_limit()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId = new string('s', 129),
            message = "oi"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_accepts_a_message_at_the_contract_limit()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId = "anonymous-session",
            message = new string('a', 500)
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
