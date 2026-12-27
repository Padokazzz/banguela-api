using Banguela.Api.Games;

namespace Banguela.Api.Chat;

public sealed class VisitorSession(string id, DateTimeOffset now)
{
    internal object Sync { get; } = new();
    internal string Id { get; } = id;
    internal DateTimeOffset CreatedAt { get; set; } = now;
    internal DateTimeOffset LastActivity { get; set; } = now;
    internal string? Name { get; set; }
    internal string? LastTopic { get; set; }
    internal string? LastProjectId { get; set; }
    internal HashSet<string> SeenProjects { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, int> GameScores { get; } = new(StringComparer.Ordinal);
    internal GameProgress? ActiveGame { get; set; }
    internal int BalloonCount { get; set; }
}
