namespace Banguela.Api.Contracts;

public sealed record ChatRequest(
    string? SessionId,
    string? Message,
    string? Locale = "pt-BR",
    PageContext? Context = null);

public sealed record PageContext(
    string? Section = null,
    string? ProjectId = null,
    string? Path = null,
    string? Referrer = null);
