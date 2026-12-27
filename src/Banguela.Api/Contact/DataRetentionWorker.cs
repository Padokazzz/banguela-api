using Banguela.Api.Data;

namespace Banguela.Api.Contact;

public sealed class DataRetentionWorker(
    IConversationStore conversationStore,
    ILogger<DataRetentionWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            var now = DateTimeOffset.UtcNow;
            conversationStore.DeleteExpiredData(now - Retention, now - SessionLifetime);
            logger.LogDebug("Expired anonymous conversation metadata was removed.");
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
