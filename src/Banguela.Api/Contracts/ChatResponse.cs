namespace Banguela.Api.Contracts;

/// <summary>Reply and optional widget instructions returned by the chat endpoint.</summary>
public sealed record ChatResponse(
    string Reply,
    IReadOnlyList<ChatSuggestion> Suggestions,
    PageAction Action,
    string Mood,
    System.Text.Json.JsonElement? Game);

/// <summary>A clickable follow-up message for the visitor.</summary>
public sealed record ChatSuggestion(string Label, string Message);

/// <summary>An optional navigation intent for the portfolio widget to execute.</summary>
public sealed record PageAction(
    PageActionType Type,
    string? Section = null,
    string? ProjectId = null);

/// <summary>Supported navigation intents understood by the portfolio widget.</summary>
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
