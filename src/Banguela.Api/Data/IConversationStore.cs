namespace Banguela.Api.Data;

public interface IConversationStore
{
    SessionSnapshot? LoadSession(string sessionHash);

    IReadOnlyDictionary<string, int> LoadGameScores(string sessionHash);

    StoredGameState? LoadActiveGame(string sessionHash);

    void SaveSessionState(
        string sessionHash,
        SessionSnapshot session,
        IReadOnlyDictionary<string, int> scores,
        StoredGameState? activeGame);

    void RecordChatEvent(
        string sessionHash,
        string intent,
        string? projectId,
        bool blockedAsInjection,
        DateTimeOffset createdAt);

    ContactIntentReceipt CreateContactIntent(
        string sessionHash,
        string category,
        bool notifierConfigured,
        DateTimeOffset createdAt);

    IReadOnlyList<PendingContactIntent> GetPendingContactIntents(int limit, DateTimeOffset now);

    void MarkContactIntentSent(long id, DateTimeOffset sentAt);

    void MarkContactIntentFailed(long id, DateTimeOffset retryAt, DateTimeOffset attemptedAt);

    void ActivatePendingContactIntents();

    void DeleteExpiredData(DateTimeOffset eventCutoff, DateTimeOffset sessionCutoff);
}

public sealed record SessionSnapshot(
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivity,
    string? LastTopic,
    string? LastProjectId,
    IReadOnlyList<string> SeenProjects);

public sealed record PendingContactIntent(long Id, string Category, DateTimeOffset CreatedAt, int AttemptCount);

public sealed record ContactIntentReceipt(long Id, string DeliveryStatus, DateTimeOffset CreatedAt);

public sealed record StoredGameState(
    string Id,
    int Round,
    string Prompt,
    IReadOnlyList<string> AcceptedAnswers,
    int AttemptsRemaining,
    string? Secret,
    int Score);
