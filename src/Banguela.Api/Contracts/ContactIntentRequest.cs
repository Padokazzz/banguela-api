namespace Banguela.Api.Contracts;

/// <summary>Anonymous contact category submitted by the portfolio widget.</summary>
public sealed record ContactIntentRequest(string? SessionId, string? Category);
