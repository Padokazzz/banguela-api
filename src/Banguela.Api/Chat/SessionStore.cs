using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Banguela.Api.Rag;

namespace Banguela.Api.Chat;

public sealed class SessionStore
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
                    throw new InvalidOperationException("The anonymous session capacity is temporarily full.");
                }
            }

            var created = new VisitorSession(sessionId, now);
            if (_sessions.TryAdd(sessionId, created))
            {
                return created;
            }
        }
    }

    public int NextBalloonIndex(VisitorSession session)
    {
        lock (session.Sync)
        {
            session.BalloonCount++;
            return session.BalloonCount - 1;
        }
    }

    public IReadOnlyDictionary<string, int> GetGameScores(VisitorSession session)
    {
        lock (session.Sync)
        {
            return new Dictionary<string, int>(session.GameScores, StringComparer.Ordinal);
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
