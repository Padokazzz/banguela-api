namespace Banguela.Api.Chat;

public sealed record BalloonOption(
    string Id,
    string Text,
    string Message,
    string Mood,
    string? Section,
    string? ProjectId,
    string Visibility);
