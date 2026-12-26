namespace Banguela.Api.Games;

internal sealed class GameProgress(
    string id,
    int round,
    string prompt,
    string[] acceptedAnswers,
    int attemptsRemaining,
    string? secret = null)
{
    public string Id { get; } = id;
    public int Round { get; set; } = round;
    public string Prompt { get; set; } = prompt;
    public string[] AcceptedAnswers { get; set; } = acceptedAnswers;
    public int AttemptsRemaining { get; set; } = attemptsRemaining;
    public string? Secret { get; set; } = secret;
    public int Score { get; set; }
}
