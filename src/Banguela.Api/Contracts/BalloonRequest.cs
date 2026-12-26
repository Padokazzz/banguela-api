namespace Banguela.Api.Contracts;

/// <summary>Anonymous session and page context used to select a proactive balloon.</summary>
public sealed record BalloonRequest(string? SessionId, PageContext? Context = null);
