namespace Banguela.Api.Contracts;

/// <summary>Persisted contact event and its explicit notification queue state.</summary>
public sealed record ContactIntentResponse(long Id, string NotificationStatus, DateTimeOffset CreatedAt);
