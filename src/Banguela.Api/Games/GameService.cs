using System.Text.Json;
using Banguela.Api.Chat;
using Banguela.Api.Contracts;
using Banguela.Api.Rag;

namespace Banguela.Api.Games;

public sealed class GameService(SessionStore sessions)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly GameDefinition[] Definitions =
    [
        new("case-mystery", "Caso misterioso", "caso misterioso", "Mystery case", "mystery case"),
        new("stack-quiz", "Quiz de stack", "quiz de stack", "Stack quiz", "stack quiz"),
        new("pokemon-types", "Memória de tipos Pokémon", "tipos pokemon", "Pokémon type memory", "pokemon type"),
        new("musical-notes", "Notas musicais", "notas musicais", "Musical notes", "musical notes"),
        new("riddles", "Enigmas", "enigmas", "Riddles", "riddles"),
        new("rock-paper-scissors", "Pedra, papel e tesoura", "pedra papel tesoura", "Rock, paper, scissors", "rock paper scissors"),
        new("guess-number", "Adivinhe o número", "adivinhe o numero", "Guess the number", "guess the number")
    ];

    public bool TryHandle(
        VisitorSession session,
        string message,
        bool isEnglish,
        out ChatResponse response)
    {
        var normalized = QuestionAnalyzer.Normalize(message);
        lock (session.Sync)
        {
            if (session.ActiveGame is { } activeGame)
            {
                if (IsCancellation(normalized))
                {
                    session.ActiveGame = null;
                    response = Build(
                        session,
                        isEnglish ? "Game stopped. Pick a project or start a different game." : "Jogo encerrado. Você pode explorar um projeto ou escolher outro jogo.",
                        null,
                        isEnglish);
                    return true;
                }

                response = PlayTurn(session, activeGame, normalized, isEnglish);
                sessions.Persist(session);
                return true;
            }

            var requestedGame = Definitions.FirstOrDefault(definition =>
                ContainsPhrase(normalized, definition.PortugueseTrigger)
                || ContainsPhrase(normalized, definition.EnglishTrigger));
            if (requestedGame is not null)
            {
                session.ActiveGame = StartGame(requestedGame.Id, isEnglish);
                response = Build(session, session.ActiveGame.Prompt, session.ActiveGame, isEnglish);
                sessions.Persist(session);
                return true;
            }

            if (IsGameMenuRequest(normalized))
            {
                response = GameMenu(isEnglish);
                return true;
            }
        }

        response = null!;
        return false;
    }

    private static GameProgress StartGame(string id, bool isEnglish) =>
        id switch
        {
            "case-mystery" => new(
                id,
                1,
                isEnglish
                    ? "A room is locked. There is broken glass and water on the floor, but no one escaped. What broke?"
                    : "Uma sala está trancada. Há vidro quebrado e água no chão, mas ninguém fugiu. O que quebrou?",
                ["aquario", "aquarium", "fishbowl"],
                3),
            "stack-quiz" => StackQuestion(id, 1, isEnglish),
            "pokemon-types" => new(
                id,
                1,
                isEnglish
                    ? "In the type chart, which two types are super effective against Water?"
                    : "Na tabela de tipos, quais dois tipos são super eficazes contra Água?",
                ["planta eletrico", "grass electric", "electric grass"],
                1),
            "musical-notes" => new(
                id,
                1,
                isEnglish
                    ? "Repeat this note sequence in order: C, E, G."
                    : "Repita esta sequência de notas na ordem: Dó, Mi, Sol.",
                ["do mi sol", "c e g"],
                1),
            "riddles" => new(
                id,
                1,
                isEnglish
                    ? "What gets bigger the more you take away from it?"
                    : "O que fica maior quanto mais você tira?",
                ["buraco", "hole"],
                2),
            "rock-paper-scissors" => new(
                id,
                1,
                isEnglish ? "Choose rock, paper, or scissors." : "Escolha pedra, papel ou tesoura.",
                [],
                1,
                new[] { "pedra", "papel", "tesoura" }[Random.Shared.Next(3)]),
            "guess-number" => new(
                id,
                1,
                isEnglish
                    ? "I'm thinking of a number from 1 to 10. What's your guess?"
                    : "Pensei em um número de 1 a 10. Qual é o seu palpite?",
                [],
                3,
                Random.Shared.Next(1, 11).ToString()),
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown game.")
        };

    private ChatResponse PlayTurn(
        VisitorSession session,
        GameProgress game,
        string answer,
        bool isEnglish)
    {
        if (game.Id == "stack-quiz")
        {
            var correct = ContainsAny(answer, game.AcceptedAnswers);
            var correctAnswer = game.AcceptedAnswers[0];
            if (correct)
            {
                AwardPoint(session, game);
            }

            if (game.Round == 3)
            {
                var reveal = correct
                    ? string.Empty
                    : isEnglish
                        ? $"The answer was {correctAnswer}. "
                        : $"A resposta era {correctAnswer}. ";
                return Finish(session, game, correct, isEnglish, reveal);
            }

            var next = StackQuestion(game.Id, game.Round + 1, isEnglish);
            game.Round = next.Round;
            game.Prompt = next.Prompt;
            game.AcceptedAnswers = next.AcceptedAnswers;
            game.AttemptsRemaining = next.AttemptsRemaining;
            var feedback = correct
                ? (isEnglish ? "Correct. Next question: " : "Certo. Próxima: ")
                : (isEnglish ? $"Not quite; the answer was {correctAnswer}. Next question: " : $"Não dessa vez; era {correctAnswer}. Próxima: ");
            return Build(session, feedback + game.Prompt, game, isEnglish);
        }

        if (game.Id == "rock-paper-scissors")
        {
            var userChoice = NormalizeChoice(answer);
            if (userChoice is null)
            {
                return Build(
                    session,
                    isEnglish ? "Use rock, paper, or scissors." : "Vale pedra, papel ou tesoura.",
                    game,
                    isEnglish);
            }

            var result = CompareChoices(userChoice, game.Secret!);
            var won = result > 0;
            if (won)
            {
                AwardPoint(session, game);
            }

            var outcome = result switch
            {
                0 => isEnglish ? "It's a draw. " : "Empate. ",
                > 0 => isEnglish ? "You win. " : "Você venceu. ",
                _ => isEnglish ? "I win. " : "Eu venci. "
            };
            var choice = isEnglish ? TranslateChoice(game.Secret!, true) : game.Secret;
            var reveal = isEnglish
                ? $"I chose {choice}. {outcome}"
                : $"Eu escolhi {choice}. {outcome}";
            return Finish(session, game, won, isEnglish, reveal);
        }

        if (game.Id == "guess-number")
        {
            if (!int.TryParse(answer, out var guess) || guess is < 1 or > 10)
            {
                return Build(
                    session,
                    isEnglish ? "Pick a whole number from 1 to 10." : "Escolha um número inteiro entre 1 e 10.",
                    game,
                    isEnglish);
            }

            var secret = int.Parse(game.Secret!);
            if (guess == secret)
            {
                AwardPoint(session, game);
                return Finish(
                    session,
                    game,
                    true,
                    isEnglish,
                    isEnglish ? $"Correct, it was {secret}. " : $"Acertou: era {secret}. ");
            }

            game.AttemptsRemaining--;
            if (game.AttemptsRemaining == 0)
            {
                return Finish(
                    session,
                    game,
                    false,
                    isEnglish,
                    isEnglish ? $"No attempts left; it was {secret}. " : $"Acabaram as tentativas; era {secret}. ");
            }

            var hint = guess < secret
                ? (isEnglish ? "Higher." : "Mais alto.")
                : (isEnglish ? "Lower." : "Mais baixo.");
            return Build(session, hint, game, isEnglish);
        }

        var isCorrect = game.Id == "pokemon-types"
            ? ContainsAny(answer, ["planta", "grass"])
              && ContainsAny(answer, ["eletrico", "electric"])
            : game.Id == "musical-notes"
                ? ContainsSequence(answer, game.AcceptedAnswers)
                : ContainsAny(answer, game.AcceptedAnswers);

        if (isCorrect)
        {
            AwardPoint(session, game);
            return Finish(session, game, true, isEnglish);
        }

        game.AttemptsRemaining--;
        if (game.AttemptsRemaining == 0)
        {
            var correctAnswer = game.AcceptedAnswers[0];
            return Finish(
                session,
                game,
                false,
                isEnglish,
                isEnglish ? $"The answer was {correctAnswer}. " : $"A resposta era {correctAnswer}. ");
        }

        var clue = game.Id == "case-mystery"
            ? (isEnglish ? "Hint: the water came from a glass home for a fish." : "Dica: a água veio da casa de vidro de um peixe.")
            : (isEnglish ? "Not yet. Try once more." : "Ainda não. Tente mais uma vez.");
        return Build(session, clue, game, isEnglish);
    }

    private static GameProgress StackQuestion(string id, int round, bool isEnglish)
    {
        var prompt = round switch
        {
            1 => isEnglish
                ? "Which is Leonardo's primary front-end: React or Angular?"
                : "Qual é o front-end principal do Leonardo: React ou Angular?",
            2 => isEnglish
                ? "Which message broker was implemented with a worker in FinTrack?"
                : "Qual mensageria foi implementada com worker no FinTrack?",
            _ => isEnglish
                ? "Which mobile framework was part of Ludare's migration?"
                : "Qual framework mobile fez parte da migração da Ludare?"
        };

        string[] accepted = round switch
        {
            1 => ["react"],
            2 => ["rabbitmq", "rabbit mq"],
            _ => ["flutter"]
        };
        return new GameProgress(id, round, prompt, accepted, 1);
    }

    private ChatResponse Finish(
        VisitorSession session,
        GameProgress game,
        bool won,
        bool isEnglish,
        string prefix = "")
    {
        session.ActiveGame = null;
        var projectId = game.Id == "stack-quiz" ? "fintrack" : "banguela-api";
        var projectName = projectId == "fintrack" ? "FinTrack" : "Banguela API";
        var ending = isEnglish
            ? $"Game over: {game.Score} point(s). Want to see {projectName} or contact Leonardo?"
            : $"Fim de jogo: {game.Score} ponto(s). Quer conhecer {projectName} ou falar com o Leonardo?";
        return Build(
            session,
            prefix + ending,
            game,
            isEnglish,
            new PageAction(PageActionType.GoToProject, ProjectId: projectId),
            completed: true,
            won: won);
    }

    private static void AwardPoint(VisitorSession session, GameProgress game)
    {
        game.Score++;
        session.GameScores[game.Id] = session.GameScores.GetValueOrDefault(game.Id) + 1;
    }

    private ChatResponse Build(
        VisitorSession session,
        string reply,
        GameProgress? game,
        bool isEnglish,
        PageAction? action = null,
        bool completed = false,
        bool won = false)
    {
        var suggestions = completed
            ? isEnglish
                ? new[]
                {
                    new ChatSuggestion("View project", game?.Id == "stack-quiz" ? "FinTrack" : "Banguela API"),
                    new ChatSuggestion("Contact", "How can I contact Leonardo?")
                }
                : new[]
                {
                    new ChatSuggestion("Ver projeto", game?.Id == "stack-quiz" ? "FinTrack" : "Banguela API"),
                    new ChatSuggestion("Falar com Leonardo", "Como entro em contato?")
                }
            : game is not null
                ? [new ChatSuggestion(isEnglish ? "Stop game" : "Parar jogo", isEnglish ? "stop game" : "parar jogo")]
                : [];

        var gameState = game is null
            ? (JsonElement?)null
            : JsonSerializer.SerializeToElement(new
            {
                id = game.Id,
                status = completed ? "completed" : "active",
                round = game.Round,
                score = game.Score,
                attemptsRemaining = game.AttemptsRemaining,
                scores = sessions.GetGameScores(session)
            }, JsonOptions);

        return new ChatResponse(
            reply,
            suggestions,
            action ?? new PageAction(PageActionType.None),
            won ? "celebrating" : "idle",
            gameState);
    }

    private static ChatResponse GameMenu(bool isEnglish)
    {
        var suggestions = Definitions.Select(definition => new ChatSuggestion(
            isEnglish ? definition.EnglishName : definition.PortugueseName,
            isEnglish ? definition.EnglishTrigger : definition.PortugueseTrigger)).ToArray();

        return new ChatResponse(
            isEnglish ? "Pick a game. I promise to keep the score." : "Escolha um jogo. Prometo contar os pontos.",
            suggestions,
            new PageAction(PageActionType.ScrollToSection, Section: "jogos"),
            "idle",
            null);
    }

    private static bool IsGameMenuRequest(string normalized) =>
        ContainsPhrase(normalized, "jogar")
        || ContainsPhrase(normalized, "quero jogar")
        || ContainsPhrase(normalized, "vamos jogar")
        || ContainsPhrase(normalized, "jogos")
        || ContainsPhrase(normalized, "games")
        || ContainsPhrase(normalized, "play a game")
        || ContainsPhrase(normalized, "lets play")
        || normalized == "jogo";

    private static bool IsCancellation(string normalized) =>
        ContainsPhrase(normalized, "parar jogo")
        || ContainsPhrase(normalized, "encerrar jogo")
        || ContainsPhrase(normalized, "cancelar")
        || ContainsPhrase(normalized, "stop game")
        || ContainsPhrase(normalized, "quit");

    private static bool ContainsAny(string normalized, IEnumerable<string> answers) =>
        answers.Any(answer => ContainsPhrase(normalized, answer));

    private static bool ContainsSequence(string normalized, IEnumerable<string> answers) =>
        answers.Any(answer => normalized == answer || normalized.EndsWith(" " + answer, StringComparison.Ordinal));

    private static bool ContainsPhrase(string normalized, string phrase) =>
        normalized == phrase
        || normalized.StartsWith(phrase + " ", StringComparison.Ordinal)
        || normalized.Contains(" " + phrase + " ", StringComparison.Ordinal)
        || normalized.EndsWith(" " + phrase, StringComparison.Ordinal);

    private static string? NormalizeChoice(string normalized) => normalized switch
    {
        "pedra" or "rock" => "pedra",
        "papel" or "paper" => "papel",
        "tesoura" or "scissors" or "scissor" => "tesoura",
        _ => null
    };

    private static int CompareChoices(string player, string opponent)
    {
        if (player == opponent)
        {
            return 0;
        }

        return (player, opponent) switch
        {
            ("pedra", "tesoura") or ("papel", "pedra") or ("tesoura", "papel") => 1,
            _ => -1
        };
    }

    private static string TranslateChoice(string choice, bool isEnglish) => isEnglish
        ? choice switch
        {
            "pedra" => "rock",
            "papel" => "paper",
            _ => "scissors"
        }
        : choice;

    private sealed record GameDefinition(
        string Id,
        string PortugueseName,
        string PortugueseTrigger,
        string EnglishName,
        string EnglishTrigger);
}
