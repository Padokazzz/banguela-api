namespace Banguela.Api.Contracts;

/// <summary>Anonymous visitor message and optional lightweight page context.</summary>
public sealed record ChatRequest(
    string? SessionId,
    string? Message,
    string? Locale = "pt-BR",
    PageContext? Context = null);

/// <summary>Non-sensitive page location hints supplied by the portfolio widget.</summary>
public sealed record PageContext(
    string? Section = null,
    string? ProjectId = null,
    string? Path = null,
    string? Referrer = null);
