using Banguela.Api.Chat;

namespace Banguela.Api.Security;

public sealed class InMemoryRequestRateLimiter : IRequestRateLimiter
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private const int SessionLimit = 20;
    private const int AddressLimit = 60;
    private const int MaximumTrackedBuckets = 10_000;

    private readonly object _sync = new();
    private readonly Dictionary<string, RateBucket> _buckets = new(StringComparer.Ordinal);
    private int _requestsSinceSweep;

    public bool TryAcquire(string sessionId, string? remoteAddress, DateTimeOffset now, out int retryAfterSeconds)
    {
        var sessionKey = "session:" + SessionKeyHasher.Hash(sessionId);
        var addressKey = "address:" + (string.IsNullOrWhiteSpace(remoteAddress) ? "unknown" : remoteAddress);
        lock (_sync)
        {
            if (++_requestsSinceSweep >= 128)
            {
                Sweep(now);
                _requestsSinceSweep = 0;
            }

            var sessionAllowed = CanAcquire(sessionKey, SessionLimit, now, out var sessionRetry);
            var addressAllowed = CanAcquire(addressKey, AddressLimit, now, out var addressRetry);
            if (!sessionAllowed || !addressAllowed)
            {
                retryAfterSeconds = Math.Max(sessionRetry, addressRetry);
                return false;
            }

            var newBuckets = (_buckets.ContainsKey(sessionKey) ? 0 : 1)
                             + (_buckets.ContainsKey(addressKey) ? 0 : 1);
            if (_buckets.Count + newBuckets > MaximumTrackedBuckets)
            {
                Sweep(now);
                if (_buckets.Count + newBuckets > MaximumTrackedBuckets)
                {
                    retryAfterSeconds = (int)Window.TotalSeconds;
                    return false;
                }
            }

            Increment(sessionKey, now);
            Increment(addressKey, now);
            retryAfterSeconds = 0;
            return true;
        }
    }

    private bool CanAcquire(string key, int limit, DateTimeOffset now, out int retryAfterSeconds)
    {
        if (!_buckets.TryGetValue(key, out var bucket) || now - bucket.WindowStartedAt >= Window)
        {
            retryAfterSeconds = 0;
            return true;
        }

        retryAfterSeconds = Math.Max(
            1,
            (int)Math.Ceiling((bucket.WindowStartedAt + Window - now).TotalSeconds));
        return bucket.Count < limit;
    }

    private void Increment(string key, DateTimeOffset now)
    {
        if (!_buckets.TryGetValue(key, out var bucket) || now - bucket.WindowStartedAt >= Window)
        {
            _buckets[key] = new RateBucket(now, 1);
            return;
        }

        _buckets[key] = bucket with { Count = bucket.Count + 1 };
    }

    private void Sweep(DateTimeOffset now)
    {
        var expiredKeys = _buckets
            .Where(pair => now - pair.Value.WindowStartedAt >= Window)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (var key in expiredKeys)
            _buckets.Remove(key);
    }

    private sealed record RateBucket(DateTimeOffset WindowStartedAt, int Count);
}

public static class RateLimitResponse
{
    public static IResult? Check(
        HttpContext context,
        IRequestRateLimiter limiter,
        string sessionId)
    {
        if (limiter.TryAcquire(
                sessionId,
                context.Connection.RemoteIpAddress?.ToString(),
                DateTimeOffset.UtcNow,
                out var retryAfter))
        {
            return null;
        }

        context.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return TypedResults.Problem(
            statusCode: StatusCodes.Status429TooManyRequests,
            title: "Too many requests",
            detail: "Request limit exceeded. Please try again later.");
    }
}
