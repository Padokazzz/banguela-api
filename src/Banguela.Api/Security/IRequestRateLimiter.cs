namespace Banguela.Api.Security;

public interface IRequestRateLimiter
{
    bool TryAcquire(string sessionId, string? remoteAddress, DateTimeOffset now, out int retryAfterSeconds);
}
