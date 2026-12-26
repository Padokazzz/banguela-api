using System.Text.Json;

namespace Banguela.Api.Contracts;

public sealed record ChatResponse(
    string Reply,
    IReadOnlyList<ChatSuggestion> Suggestions,
    PageAction Action,
    string Mood,
    JsonElement? Game)
{
    public static ChatResponse Initial { get; } = new(
        "Meu cérebro ainda está sendo preparado. A conversa completa chega na próxima etapa.",
        [],
        new PageAction(PageActionType.None),
        "idle",
        null);
}

public sealed record ChatSuggestion(string Label, string Message);

public sealed record PageAction(
    PageActionType Type,
    string? Section = null,
    string? ProjectId = null);

public enum PageActionType
{
    ScrollToSection,
    GoToProject,
    OpenDemo,
    OpenContact,
    OpenBlog,
    OpenResume,
    None
}
