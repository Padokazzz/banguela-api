namespace Banguela.Api.Contracts;

/// <summary>Curated short text and follow-up message for the portfolio widget.</summary>
public sealed record BalloonResponse(string Text, string Message, string Mood);
