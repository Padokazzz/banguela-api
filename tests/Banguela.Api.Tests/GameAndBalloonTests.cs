using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Banguela.Api.Chat;
using Banguela.Api.Data;
using Banguela.Api.Games;
using Banguela.Api.Rag;
using Microsoft.Extensions.DependencyInjection;

namespace Banguela.Api.Tests;

public sealed class GameAndBalloonTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public GameAndBalloonTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Game_menu_returns_seven_clickable_games_without_starting_one()
    {
        using var document = await AskAsync(Guid.NewGuid().ToString("N"), "Quais jogos existem?");
        var root = document.RootElement;

        Assert.Equal(JsonValueKind.Null, root.GetProperty("game").ValueKind);
        Assert.Equal(7, root.GetProperty("suggestions").GetArrayLength());
        Assert.Equal("scrollToSection", root.GetProperty("action").GetProperty("type").GetString());
    }

    [Theory]
    [InlineData("caso misterioso", "aquário", "case-mystery")]
    [InlineData("quiz de stack", "React", "stack-quiz")]
    [InlineData("tipos Pokémon", "planta e elétrico", "pokemon-types")]
    [InlineData("notas musicais", "dó mi sol", "musical-notes")]
    [InlineData("enigmas", "buraco", "riddles")]
    [InlineData("pedra papel tesoura", "pedra", "rock-paper-scissors")]
    [InlineData("adivinhe o número", "1", "guess-number")]
    public async Task Games_start_and_accept_a_valid_answer(string game, string answer, string expectedGameId)
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var start = await AskAsync(sessionId, game);

        Assert.Equal(expectedGameId, start.RootElement.GetProperty("game").GetProperty("id").GetString());

        if (expectedGameId == "stack-quiz")
        {
            using var second = await AskAsync(sessionId, answer);
            Assert.Equal(2, second.RootElement.GetProperty("game").GetProperty("round").GetInt32());
            using var third = await AskAsync(sessionId, "RabbitMQ");
            Assert.Equal(3, third.RootElement.GetProperty("game").GetProperty("round").GetInt32());
            using var finish = await AskAsync(sessionId, "Flutter");

            Assert.Equal("completed", finish.RootElement.GetProperty("game").GetProperty("status").GetString());
            Assert.Equal(3, finish.RootElement.GetProperty("game").GetProperty("score").GetInt32());
            Assert.Equal("fintrack", finish.RootElement.GetProperty("action").GetProperty("projectId").GetString());
            return;
        }

        if (expectedGameId == "guess-number")
        {
            using var first = await AskAsync(sessionId, answer);
            var state = first.RootElement.GetProperty("game").GetProperty("status").GetString();
            if (state == "active")
            {
                using var second = await AskAsync(sessionId, "2");
                state = second.RootElement.GetProperty("game").GetProperty("status").GetString();
                if (state == "active")
                {
                    using var third = await AskAsync(sessionId, "3");
                    state = third.RootElement.GetProperty("game").GetProperty("status").GetString();
                }
            }

            Assert.Equal("completed", state);
            return;
        }

        using var turn = await AskAsync(sessionId, answer);
        Assert.Equal("completed", turn.RootElement.GetProperty("game").GetProperty("status").GetString());
        Assert.Equal("goToProject", turn.RootElement.GetProperty("action").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Game_score_is_kept_in_the_anonymous_session()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var start = await AskAsync(sessionId, "quiz de stack");
        using var first = await AskAsync(sessionId, "React");
        using var second = await AskAsync(sessionId, "RabbitMQ");
        using var finish = await AskAsync(sessionId, "Flutter");

        Assert.Equal(3, finish.RootElement.GetProperty("game")
            .GetProperty("scores").GetProperty("stack-quiz").GetInt32());
    }

    [Fact]
    public async Task Game_score_is_restored_from_sqlite_after_session_store_restart()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var start = await AskAsync(sessionId, "quiz de stack");
        using var first = await AskAsync(sessionId, "React");
        using var second = await AskAsync(sessionId, "RabbitMQ");
        using var finish = await AskAsync(sessionId, "Flutter");

        var repository = _factory.Services.GetRequiredService<IConversationStore>();
        var restartedSessions = new SessionStore(repository);
        var resumedSession = restartedSessions.Track(sessionId, "oi", QuestionIntent.General, null);

        Assert.Equal(3, restartedSessions.GetGameScores(resumedSession)["stack-quiz"]);
    }

    [Fact]
    public async Task Active_game_is_restored_from_sqlite_after_session_store_restart()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var start = await AskAsync(sessionId, "caso misterioso");

        var repository = _factory.Services.GetRequiredService<IConversationStore>();
        var restartedSessions = new SessionStore(repository);
        var resumedSession = restartedSessions.Track(sessionId, "oi", QuestionIntent.General, null);
        var restartedGames = new GameService(restartedSessions);

        Assert.True(restartedGames.TryHandle(resumedSession, "aquário", false, out var result));
        Assert.Equal("completed", result.Game!.Value.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Visitor_name_is_remembered_only_for_the_same_session()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var introduction = await AskAsync(sessionId, "Meu nome é Ada.");
        using var recall = await AskAsync(sessionId, "Qual é meu nome?");
        using var separateSession = await AskAsync(Guid.NewGuid().ToString("N"), "Qual é meu nome?");

        Assert.Contains("Ada", introduction.RootElement.GetProperty("reply").GetString(), StringComparison.Ordinal);
        Assert.Contains("Ada", recall.RootElement.GetProperty("reply").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Ada", separateSession.RootElement.GetProperty("reply").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrong_final_answers_reveal_the_answer_and_end_the_game()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var start = await AskAsync(sessionId, "caso misterioso");
        using var first = await AskAsync(sessionId, "um copo");
        using var second = await AskAsync(sessionId, "uma janela");
        using var finish = await AskAsync(sessionId, "uma garrafa");

        Assert.Equal("active", first.RootElement.GetProperty("game").GetProperty("status").GetString());
        Assert.Equal("active", second.RootElement.GetProperty("game").GetProperty("status").GetString());
        Assert.Equal("completed", finish.RootElement.GetProperty("game").GetProperty("status").GetString());
        Assert.Contains("aquario", finish.RootElement.GetProperty("reply").GetString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancelling_a_game_clears_only_that_sessions_active_game()
    {
        var sessionId = Guid.NewGuid().ToString("N");
        using var start = await AskAsync(sessionId, "enigmas");
        using var cancel = await AskAsync(sessionId, "parar jogo");

        Assert.Equal("active", start.RootElement.GetProperty("game").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, cancel.RootElement.GetProperty("game").ValueKind);
    }

    [Fact]
    public async Task Balloon_uses_project_context_and_excludes_chat_only_story()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/balloon", new
        {
            sessionId = Guid.NewGuid().ToString("N"),
            context = new { section = "projetos", projectId = "fintrack" }
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.Contains("RabbitMQ", root.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("lugar seguro", root.GetProperty("text").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal("idle", root.GetProperty("mood").GetString());
    }

    [Fact]
    public async Task Balloon_rejects_an_invalid_session_id()
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/balloon", new
        {
            sessionId = new string('s', 129)
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<JsonDocument> AskAsync(string sessionId, string message)
    {
        using var response = await _client.PostAsJsonAsync("/api/v1/chat", new
        {
            sessionId,
            message,
            locale = "pt-BR"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
