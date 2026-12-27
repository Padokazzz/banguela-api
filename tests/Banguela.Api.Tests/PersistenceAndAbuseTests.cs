using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Banguela.Api.Chat;
using Banguela.Api.Data;
using Banguela.Api.Games;
using Banguela.Api.Rag;
using Banguela.Api.Security;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Banguela.Api.Tests;

public sealed class PersistenceAndAbuseTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public PersistenceAndAbuseTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Contact_intent_is_queued_without_collecting_free_text()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var response = await _client.PostAsJsonAsync("/api/v1/contact-intent", new
        {
            sessionId,
            category = "job"
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("pendingConfiguration", document.RootElement.GetProperty("notificationStatus").GetString());

        using var connection = OpenDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT category, delivery_status
            FROM contact_intents
            WHERE session_hash = $session_hash;
            """;
        command.Parameters.AddWithValue("$session_hash", SessionKeyHasher.Hash(sessionId));
        using var reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal("job", reader.GetString(0));
        Assert.Equal("pending_configuration", reader.GetString(1));
        Assert.False(reader.Read());
    }

    [Fact]
    public async Task Contact_intent_rejects_unapproved_categories()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/contact-intent", new
        {
            sessionId = Guid.NewGuid().ToString("N"),
            category = "free-form visitor text"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Chat_contact_interest_is_queued_with_a_category_only()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId,
            message = "Estou procurando uma vaga.",
            locale = "pt-BR"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var connection = OpenDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT category
            FROM contact_intents
            WHERE session_hash = $session_hash;
            """;
        command.Parameters.AddWithValue("$session_hash", SessionKeyHasher.Hash(sessionId));
        Assert.Equal("job", command.ExecuteScalar());
    }

    [Fact]
    public async Task Chat_detection_and_explicit_widget_intent_are_deduplicated()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var chatResponse = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId,
            message = "Estou procurando uma vaga.",
            locale = "pt-BR"
        });
        Assert.Equal(HttpStatusCode.OK, chatResponse.StatusCode);

        using var intentResponse = await _client.PostAsJsonAsync("/api/v1/contact-intent", new
        {
            sessionId,
            category = "job"
        });
        Assert.Equal(HttpStatusCode.Accepted, intentResponse.StatusCode);
        using var intent = JsonDocument.Parse(await intentResponse.Content.ReadAsStringAsync());

        using var connection = OpenDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, COUNT(*)
            FROM contact_intents
            WHERE session_hash = $session_hash
            GROUP BY session_hash;
            """;
        command.Parameters.AddWithValue("$session_hash", SessionKeyHasher.Hash(sessionId));
        using var reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal(intent.RootElement.GetProperty("id").GetInt64(), reader.GetInt64(0));
        Assert.Equal(1, reader.GetInt32(1));
    }

    [Fact]
    public async Task Chat_persists_only_metadata_not_the_visitor_message()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        const string privateMessage = "Meu nome é Ada.";
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId,
            message = privateMessage,
            locale = "pt-BR"
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var connection = OpenDatabase();
        using var schemaCommand = connection.CreateCommand();
        schemaCommand.CommandText = "PRAGMA table_info(chat_events);";
        var columnNames = new List<string>();
        using (var schemaReader = schemaCommand.ExecuteReader())
        {
            while (schemaReader.Read())
            {
                columnNames.Add(schemaReader.GetString(1));
            }
        }

        Assert.DoesNotContain("message", columnNames, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("content", columnNames, StringComparer.OrdinalIgnoreCase);

        using var sessionSchemaCommand = connection.CreateCommand();
        sessionSchemaCommand.CommandText = "PRAGMA table_info(sessions);";
        using (var sessionSchemaReader = sessionSchemaCommand.ExecuteReader())
        {
            var sessionColumns = new List<string>();
            while (sessionSchemaReader.Read())
            {
                sessionColumns.Add(sessionSchemaReader.GetString(1));
            }

            Assert.DoesNotContain("name", sessionColumns, StringComparer.OrdinalIgnoreCase);
        }

        using var eventCommand = connection.CreateCommand();
        eventCommand.CommandText = """
            SELECT intent, project_id
            FROM chat_events
            WHERE session_hash = $session_hash;
            """;
        eventCommand.Parameters.AddWithValue("$session_hash", SessionKeyHasher.Hash(sessionId));
        using var eventReader = eventCommand.ExecuteReader();
        Assert.True(eventReader.Read());
        Assert.DoesNotContain(privateMessage, eventReader.GetString(0), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rate_limit_returns_429_with_retry_after_for_a_session_burst()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        HttpResponseMessage? lastResponse = null;
        for (var index = 0; index < 21; index++)
        {
            lastResponse?.Dispose();
            lastResponse = await _client.PostAsJsonAsync("/api/v1/chat", new
            {
                sessionId,
                message = "oi",
                locale = "pt-BR"
            });
        }

        var finalResponse = lastResponse ?? throw new InvalidOperationException("The rate-limit request did not run.");
        using (finalResponse)
        {
            Assert.Equal((HttpStatusCode)429, finalResponse.StatusCode);
            Assert.True(finalResponse.Headers.RetryAfter is not null);
            using var document = JsonDocument.Parse(await finalResponse.Content.ReadAsStringAsync());
            Assert.Equal(429, document.RootElement.GetProperty("status").GetInt32());
        }
    }

    [Fact]
    public async Task Cors_allows_only_the_configured_portfolio_origin()
    {
        Assert.Equal(
            "https://portfolio.test",
            _factory.Services.GetRequiredService<IConfiguration>()["BANGUELA_ALLOWED_ORIGINS"]);
        var corsPolicy = _factory.Services.GetRequiredService<IOptions<CorsOptions>>()
            .Value.GetPolicy("portfolio");
        Assert.Contains("https://portfolio.test", corsPolicy!.Origins);
        using var allowed = await SendPreflightAsync("https://portfolio.test");
        using var rejected = await SendPreflightAsync("https://other.example");

        Assert.True(
            allowed.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins),
            $"Allowed preflight returned {allowed.StatusCode} with headers {string.Join(", ", allowed.Headers.Select(header => header.Key))}.");
        Assert.Equal("https://portfolio.test", origins!.Single());
        Assert.False(rejected.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public void Rate_limiter_caps_requests_per_source_address()
    {
        var limiter = new InMemoryRequestRateLimiter();
        var now = DateTimeOffset.UtcNow;

        for (var index = 0; index < 60; index++)
        {
            Assert.True(limiter.TryAcquire($"session-{index}", "192.0.2.10", now, out _));
        }

        Assert.False(limiter.TryAcquire("session-over-limit", "192.0.2.10", now, out var retryAfter));
        Assert.InRange(retryAfter, 1, 60);
    }

    [Fact]
    public void Retention_removes_old_events_and_contact_intents()
    {
        var store = _factory.Services.GetRequiredService<IConversationStore>();
        var sessionHash = SessionKeyHasher.Hash(Guid.NewGuid().ToString("N"));
        var oldDate = DateTimeOffset.UtcNow.AddDays(-31);
        store.RecordChatEvent(sessionHash, "General", null, false, oldDate);
        store.CreateContactIntent(sessionHash, "general", true, oldDate);
        Assert.Empty(store.GetPendingContactIntents(20, DateTimeOffset.UtcNow));
        store.DeleteExpiredData(
            DateTimeOffset.UtcNow.AddDays(-30),
            DateTimeOffset.UtcNow.AddMinutes(-30));

        using var connection = OpenDatabase();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM chat_events WHERE session_hash = $session_hash),
                (SELECT COUNT(*) FROM contact_intents WHERE session_hash = $session_hash);
            """;
        command.Parameters.AddWithValue("$session_hash", sessionHash);
        using var reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal(0, reader.GetInt32(0));
        Assert.Equal(0, reader.GetInt32(1));
    }

    [Fact]
    public void Expired_session_does_not_restore_its_name_game_or_score()
    {
        var store = _factory.Services.GetRequiredService<IConversationStore>();
        var sessionId = Guid.NewGuid().ToString("N");
        var sessionHash = SessionKeyHasher.Hash(sessionId);
        var expiredAt = DateTimeOffset.UtcNow.AddMinutes(-31);
        store.SaveSessionState(
            sessionHash,
            new SessionSnapshot(expiredAt, expiredAt, "Games", null, []),
            new Dictionary<string, int> { ["riddles"] = 4 },
            new StoredGameState("riddles", 1, "O que fica maior quanto mais você tira?", ["buraco"], 1, null, 4));

        var sessions = new SessionStore(store);
        var session = sessions.Track(sessionId, "oi", QuestionIntent.General, null);
        var games = new GameService(sessions);

        Assert.Empty(sessions.GetGameScores(session));
        Assert.False(games.TryHandle(session, "buraco", false, out _));
    }

    private SqliteConnection OpenDatabase()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _factory.DatabasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    private async Task<HttpResponseMessage> SendPreflightAsync(string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/chat");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type");
        return await _client.SendAsync(request);
    }
}
