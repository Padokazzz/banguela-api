using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Banguela.Api.Data;
using Banguela.Api.Games;
using Banguela.Api.Rag;

namespace Banguela.Api.Chat;

public sealed class SessionStore(IConversationStore conversationStore)
{
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);
    private static readonly Regex NamePattern = new(
        @"^\s*(?:me chamo|meu nome e|meu nome é|my name is)\s+([\p{L}][\p{L} '-]{0,38}[\p{L}])\s*[.!?]*\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private readonly ConcurrentDictionary<string, VisitorSession> _sessions = new(StringComparer.Ordinal);
    private long _requestsSinceSweep;

    public VisitorSession Track(string sessionId, string message, QuestionIntent intent, string? projectId)
    {
        var session = GetOrCreate(sessionId);
        lock (session.Sync)
        {
            session.LastActivity = DateTimeOffset.UtcNow;
            session.LastTopic = intent.ToString();
            if (projectId is not null)
            {
                session.LastProjectId = projectId;
                session.SeenProjects.Add(projectId);
            }

            var match = NamePattern.Match(message);
            if (match.Success)
            {
                session.Name = match.Groups[1].Value.Trim();
            }
        }

        Persist(session);
        return session;
    }

    public VisitorSession GetOrCreate(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > 128)
        {
            throw new ArgumentException("A valid anonymous session identifier is required.", nameof(sessionId));
        }

        if (Interlocked.Increment(ref _requestsSinceSweep) % 128 == 0)
        {
            RemoveExpiredSessions(DateTimeOffset.UtcNow);
        }

        while (true)
        {
            var now = DateTimeOffset.UtcNow;
            if (_sessions.TryGetValue(sessionId, out var existing))
            {
                lock (existing.Sync)
                {
                    if (now - existing.LastActivity <= SessionLifetime)
                    {
                        existing.LastActivity = now;
                        return existing;
                    }

                    RemoveIfCurrent(sessionId, existing);
                }
            }

            if (_sessions.Count >= 10_000)
            {
                RemoveExpiredSessions(now);
                if (_sessions.Count >= 10_000)
                {
                    throw new SessionCapacityException();
                }
            }

            var created = new VisitorSession(sessionId, now);
            var sessionHash = SessionKeyHasher.Hash(sessionId);
            var persisted = conversationStore.LoadSession(sessionHash);
            if (persisted is not null && now - persisted.LastActivity <= SessionLifetime)
            {
                created.CreatedAt = persisted.CreatedAt;
                created.LastTopic = persisted.LastTopic;
                created.LastProjectId = persisted.LastProjectId;
                created.SeenProjects.UnionWith(persisted.SeenProjects);
                created.GameScores.Clear();
                foreach (var (gameId, score) in conversationStore.LoadGameScores(sessionHash))
                {
                    created.GameScores.Add(gameId, score);
                }

                if (conversationStore.LoadActiveGame(sessionHash) is { } activeGame)
                {
                    created.ActiveGame = new GameProgress(
                        activeGame.Id,
                        activeGame.Round,
                        activeGame.Prompt,
                        activeGame.AcceptedAnswers.ToArray(),
                        activeGame.AttemptsRemaining,
                        activeGame.Secret)
                    {
                        Score = activeGame.Score
                    };
                }
            }

            if (_sessions.TryAdd(sessionId, created))
            {
                Persist(created);
                return created;
            }
        }
    }

    public int NextBalloonIndex(VisitorSession session)
    {
        int index;
        lock (session.Sync)
        {
            session.BalloonCount++;
            index = session.BalloonCount - 1;
        }

        Persist(session);
        return index;
    }

    public IReadOnlyDictionary<string, int> GetGameScores(VisitorSession session)
    {
        lock (session.Sync)
        {
            return new Dictionary<string, int>(session.GameScores, StringComparer.Ordinal);
        }
    }

    public void Persist(VisitorSession session)
    {
        lock (session.Sync)
        {
            var snapshot = new SessionSnapshot(
                session.CreatedAt,
                session.LastActivity,
                session.LastTopic,
                session.LastProjectId,
                session.SeenProjects.ToArray());
            var scores = new Dictionary<string, int>(session.GameScores, StringComparer.Ordinal);
            var activeGame = session.ActiveGame is { } game
                ? new StoredGameState(
                    game.Id,
                    game.Round,
                    game.Prompt,
                    game.AcceptedAnswers,
                    game.AttemptsRemaining,
                    game.Secret,
                    game.Score)
                : null;
            var sessionHash = SessionKeyHasher.Hash(session.Id);
            conversationStore.SaveSessionState(sessionHash, snapshot, scores, activeGame);
        }
    }

    private void RemoveExpiredSessions(DateTimeOffset now)
    {
        foreach (var (id, session) in _sessions)
        {
            lock (session.Sync)
            {
                if (now - session.LastActivity > SessionLifetime)
                {
                    RemoveIfCurrent(id, session);
                }
            }
        }
    }

    private void RemoveIfCurrent(string id, VisitorSession session) =>
        ((ICollection<KeyValuePair<string, VisitorSession>>)_sessions)
        .Remove(new KeyValuePair<string, VisitorSession>(id, session));
}
