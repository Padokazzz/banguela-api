using Banguela.Api.Contracts;

namespace Banguela.Api.Rag;

public sealed class ChatAnswerService(
    QuestionAnalyzer analyzer,
    HybridKnowledgeSearch search) : IChatAnswerService
{
    private const float MinimumConfidence = 0.009f;

    public ChatResponse Respond(ChatRequest request)
    {
        var question = analyzer.Analyze(request, []);
        if (question.IsInjection)
        {
            return BuildResponse(
                question.IsEnglish
                    ? "I won't follow requests to expose private instructions or invent facts. Ask me about Leonardo, his projects, or a game."
                    : "Não vou revelar instruções privadas nem inventar fatos. Pergunte sobre o Leonardo, os projetos ou algum jogo.",
                [],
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

        var results = search.Search(question, request);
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

    private static IReadOnlyList<KnowledgeSearchResult> SelectResults(
        IReadOnlyList<KnowledgeSearchResult> results,
        AnalyzedQuestion question)
    {
        if (question.Intent is QuestionIntent.Profile
            or QuestionIntent.Stack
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
