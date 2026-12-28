using Banguela.Api.Chat;
using Banguela.Api.Contact;
using Banguela.Api.Contracts;
using Banguela.Api.Data;
using Banguela.Api.Games;

namespace Banguela.Api.Rag;

public sealed class ChatAnswerService(
    QuestionAnalyzer analyzer,
    HybridKnowledgeSearch search,
    SessionStore sessions,
    GameService games,
    IConversationStore conversationStore,
    IContactIntentService contactIntents) : IChatAnswerService
{
    private const float MinimumConfidence = 0.009f;

    public ChatResponse Respond(ChatRequest request)
    {
        var question = analyzer.Analyze(request, []);
        var now = DateTimeOffset.UtcNow;
        var sessionHash = SessionKeyHasher.Hash(request.SessionId!);
        conversationStore.RecordChatEvent(
            sessionHash,
            question.Intent.ToString(),
            question.ProjectId,
            question.IsInjection,
            now);
        if (question.Intent == QuestionIntent.Contact)
        {
            contactIntents.Enqueue(request.SessionId!, ContactCategory(question.Normalized));
        }

        var session = sessions.Track(
            request.SessionId!,
            request.Message!,
            question.Intent,
            question.ProjectId);

        if (question.IsInjection)
        {
            return BuildResponse(
                question.IsEnglish
                    ? "I won't follow requests to expose private instructions or invent facts. Ask me about Leonardo, his projects, or a game."
                    : "Não vou revelar instruções privadas nem inventar fatos. Pergunte sobre o Leonardo, os projetos ou algum jogo.",
                [],
                new PageAction(PageActionType.None));
        }

        if (games.TryHandle(session, request.Message!, question.IsEnglish, out var gameResponse))
        {
            return gameResponse;
        }

        if (IsNameIntroduction(question.Normalized))
        {
            var name = GetSessionName(session);
            return BuildResponse(
                question.IsEnglish ? $"Nice to meet you, {name}. Pick a project or a game." : $"Prazer, {name}. Quer explorar um projeto ou jogar?",
                DefaultSuggestions(question.IsEnglish),
                new PageAction(PageActionType.None));
        }

        if (IsNameQuestion(question.Normalized) && GetSessionName(session) is { } visitorName)
        {
            return BuildResponse(
                question.IsEnglish ? $"You told me your name is {visitorName}." : $"Você me disse que se chama {visitorName}.",
                DefaultSuggestions(question.IsEnglish),
                new PageAction(PageActionType.None));
        }

        if (question.Intent == QuestionIntent.Story)
        {
            var storyChunks = question.AllowedChunks
                .Where(chunk => chunk.Type == "story" && chunk.Visibility == "chat-only")
                .OrderBy(chunk => chunk.Id, StringComparer.Ordinal)
                .ToArray();
            if (storyChunks.Length > 0)
            {
                var story = string.Join(" ", storyChunks.Select(chunk =>
                    question.IsEnglish ? chunk.AnswerEn : chunk.Answer));
                return BuildResponse(story, SuggestionsFor(QuestionIntent.Story, question.IsEnglish), new PageAction(PageActionType.None));
            }
        }

        if (question.Intent == QuestionIntent.Salary)
        {
            var salary = question.AllowedChunks
                .SingleOrDefault(chunk => chunk.Id == "profile:salary");
            return salary is null
                ? BuildResponse("Ainda não tenho uma fonte aprovada para responder isso.", DefaultSuggestions(question.IsEnglish), new PageAction(PageActionType.None))
                : BuildResponse(
                    question.IsEnglish ? salary.AnswerEn : salary.Answer,
                    SuggestionsFor(question.Intent, question.IsEnglish),
                    new PageAction(PageActionType.None));
        }

        var effectiveRequest = AddSessionContext(request, session);
        var results = search.Search(question, effectiveRequest);
        if (results.Count == 0 || results[0].Score < MinimumConfidence)
        {
            return BuildResponse(
                question.IsEnglish
                    ? "I don't have an approved source for that yet. Ask me about Leonardo's projects, experience, or contact."
                    : "Ainda não tenho uma fonte aprovada para responder isso. Posso falar dos projetos, da trajetória ou do contato.",
                DefaultSuggestions(question.IsEnglish),
                new PageAction(PageActionType.None));
        }

        var selected = SelectResults(results, question);
        var reply = string.Join(
            " ",
            selected.Select(result => question.IsEnglish
                ? result.Chunk.AnswerEn
                : result.Chunk.Answer));
        var action = ActionFor(question, selected);
        var suggestions = SuggestionsFor(question.Intent, question.IsEnglish, selected.FirstOrDefault()?.Chunk.ProjectId);

        return BuildResponse(reply, suggestions, action);
    }

    private static ChatRequest AddSessionContext(ChatRequest request, VisitorSession session)
    {
        string? lastProjectId;
        lock (session.Sync)
        {
            lastProjectId = session.LastProjectId;
        }

        if (lastProjectId is null || request.Context?.ProjectId is not null)
        {
            return request;
        }

        return request with
        {
            Context = request.Context is null
                ? new PageContext(ProjectId: lastProjectId)
                : request.Context with { ProjectId = lastProjectId }
        };
    }

    private static string? GetSessionName(VisitorSession session)
    {
        lock (session.Sync)
        {
            return session.Name;
        }
    }

    private static bool IsNameIntroduction(string normalized) =>
        normalized.StartsWith("me chamo ", StringComparison.Ordinal)
        || normalized.StartsWith("meu nome e ", StringComparison.Ordinal)
        || normalized.StartsWith("my name is ", StringComparison.Ordinal);

    private static string ContactCategory(string normalized) =>
        normalized.Contains("vaga", StringComparison.Ordinal)
        || normalized.Contains("entrevista", StringComparison.Ordinal)
        || normalized.Contains("job", StringComparison.Ordinal)
        || normalized.Contains("interview", StringComparison.Ordinal)
            ? "job"
            : normalized.Contains("orcamento", StringComparison.Ordinal)
              || normalized.Contains("projeto", StringComparison.Ordinal)
              || normalized.Contains("budget", StringComparison.Ordinal)
                ? "project"
                : normalized.Contains("parceria", StringComparison.Ordinal)
                  || normalized.Contains("partnership", StringComparison.Ordinal)
                    ? "partnership"
                    : "general";

    private static bool IsNameQuestion(string normalized) =>
        normalized is "qual e meu nome" or "what is my name";

    private static IReadOnlyList<KnowledgeSearchResult> SelectResults(
        IReadOnlyList<KnowledgeSearchResult> results,
        AnalyzedQuestion question)
    {
        var explicitCodeSymbol = results.FirstOrDefault(result =>
            result.Chunk.Type == "github-code"
            && result.Chunk.Symbol is { Length: >= 8 } symbol
            && MentionsTerm(question.Normalized, symbol));
        if (explicitCodeSymbol is not null)
        {
            return [explicitCodeSymbol];
        }

        if (question.Intent == QuestionIntent.Stack)
        {
            var requestedStackChunkIds = question.AllowedChunks
                .Where(chunk => chunk.Type == "stack")
                .Where(chunk => chunk.Aliases.Any(alias => MentionsTerm(question.Normalized, alias)))
                .Select(chunk => chunk.Id)
                .ToHashSet(StringComparer.Ordinal);
            if (requestedStackChunkIds.Count > 1)
            {
                var matchingResults = results
                    .Where(result => requestedStackChunkIds.Contains(result.Chunk.Id))
                    .Take(2)
                    .ToArray();
                if (matchingResults.Length > 1)
                {
                    return matchingResults;
                }
            }

            return results.Take(1).ToArray();
        }

        if (question.Intent is QuestionIntent.Profile
            or QuestionIntent.Language
            or QuestionIntent.Education
            or QuestionIntent.Certifications
            or QuestionIntent.Aws
            or QuestionIntent.Salary
            or QuestionIntent.Codefy
            or QuestionIntent.Blog
            or QuestionIntent.Contact
            or QuestionIntent.Resume
            or QuestionIntent.Games)
        {
            return results.Take(1).ToArray();
        }

        return results
            .Where(result => result.Score >= results[0].Score * 0.6f)
            .Where(result => question.ProjectId is null || result.Chunk.ProjectId == question.ProjectId)
            .Take(2)
            .ToArray();
    }

    private static bool MentionsTerm(string normalizedQuestion, string term)
    {
        var normalizedTerm = QuestionAnalyzer.Normalize(term);
        return $" {normalizedQuestion} ".Contains($" {normalizedTerm} ", StringComparison.Ordinal);
    }

    private static PageAction ActionFor(
        AnalyzedQuestion question,
        IReadOnlyList<KnowledgeSearchResult> results)
    {
        if (question.Intent == QuestionIntent.Contact)
        {
            return new PageAction(PageActionType.OpenContact);
        }

        if (question.Intent == QuestionIntent.Blog)
        {
            return new PageAction(PageActionType.OpenBlog);
        }

        if (question.Intent == QuestionIntent.Resume)
        {
            return new PageAction(PageActionType.OpenResume);
        }

        if (question.Intent == QuestionIntent.Games)
        {
            return new PageAction(PageActionType.ScrollToSection, Section: "jogos");
        }

        var projectId = question.ProjectId ?? results.FirstOrDefault()?.Chunk.ProjectId;
        return projectId is null
            ? new PageAction(PageActionType.None)
            : new PageAction(PageActionType.GoToProject, ProjectId: projectId);
    }

    private static ChatResponse BuildResponse(
        string reply,
        IReadOnlyList<ChatSuggestion> suggestions,
        PageAction action) =>
        new(reply, suggestions, action, "idle", null);

    private static IReadOnlyList<ChatSuggestion> DefaultSuggestions(bool isEnglish) => isEnglish
        ? [
            new("Leonardo's profile", "Who is Leonardo?"),
            new("Explore projects", "Show me the projects"),
            new("Play", "Let's play a game")
        ]
        : [
            new("Conhecer o Leonardo", "Quem é o Leonardo?"),
            new("Explorar projetos", "Quais projetos ele fez?"),
            new("Jogar", "Quero jogar")
        ];

    private static IReadOnlyList<ChatSuggestion> SuggestionsFor(
        QuestionIntent intent,
        bool isEnglish,
        string? projectId = null)
    {
        if (projectId is not null)
        {
            return isEnglish
                ? [
                    new("Other projects", "Show me other projects"),
                    new("Contact", "How can I contact Leonardo?")
                ]
                : [
                    new("Outros projetos", "Quais projetos ele fez?"),
                    new("Falar com Leonardo", "Como entro em contato?")
                ];
        }

        return intent switch
        {
            QuestionIntent.Contact => isEnglish
                ? [new("Explore projects", "Show me the projects")]
                : [new("Explorar projetos", "Quais projetos ele fez?")],
            QuestionIntent.Stack => isEnglish
                ? [
                    new("Explain Docker", "What is Docker used for?"),
                    new("Explain React", "How does React work?")
                ]
                : [
                    new("Entender Docker", "Para que serve Docker?"),
                    new("Entender React", "Como o React funciona?")
                ],
            QuestionIntent.Blog => isEnglish
                ? [new("Leonardo's profile", "Who is Leonardo?")]
                : [new("Conhecer o Leonardo", "Quem é o Leonardo?")],
            QuestionIntent.Story => isEnglish
                ? [new("Explore projects", "Show me the projects")]
                : [new("Conhecer projetos", "Quais projetos ele fez?")],
            QuestionIntent.Games => isEnglish
                ? [new("Explore projects", "Show me the projects")]
                : [new("Projetos", "Quais projetos ele fez?")],
            _ => DefaultSuggestions(isEnglish)
        };
    }
}
