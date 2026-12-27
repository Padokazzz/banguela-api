using System.Net.Http.Json;
using Banguela.Api.Data;

namespace Banguela.Api.Contact;

public sealed class TelegramContactNotifier : IContactNotifier
{
    private readonly HttpClient _httpClient;
    private readonly string? _botToken;
    private readonly string? _chatId;

    public TelegramContactNotifier(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _botToken = configuration["BANGUELA_TELEGRAM_BOT_TOKEN"]?.Trim();
        _chatId = configuration["BANGUELA_TELEGRAM_CHAT_ID"]?.Trim();
        if (string.IsNullOrEmpty(_botToken) != string.IsNullOrEmpty(_chatId))
        {
            throw new InvalidOperationException(
                "Both BANGUELA_TELEGRAM_BOT_TOKEN and BANGUELA_TELEGRAM_CHAT_ID must be configured together.");
        }
    }

    public bool IsConfigured => !string.IsNullOrEmpty(_botToken) && !string.IsNullOrEmpty(_chatId);

    public async Task NotifyAsync(ContactIntentNotice notice, CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("Telegram contact notifications are not configured.");
        }

        var message = $"Novo interesse de contato no Banguela API.\nCategoria: {notice.Category}\nHorário UTC: {notice.CreatedAt:O}";
        using var response = await _httpClient.PostAsJsonAsync(
            $"https://api.telegram.org/bot{_botToken}/sendMessage",
            new { chat_id = _chatId, text = message },
            cancellationToken);
        response.EnsureSuccessStatusCode();
    }
}

public sealed class ContactNotificationWorker(
    IConversationStore conversationStore,
    IContactNotifier notifier,
    ILogger<ContactNotificationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!notifier.IsConfigured)
        {
            logger.LogInformation(
                "Telegram contact notifications are disabled; contact intents remain queued until credentials are configured.");
            return;
        }

        conversationStore.ActivatePendingContactIntents();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        do
        {
            await DeliverPendingAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task DeliverPendingAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var intent in conversationStore.GetPendingContactIntents(20, now))
        {
            try
            {
                await notifier.NotifyAsync(
                    new ContactIntentNotice(intent.Id, intent.Category, intent.CreatedAt),
                    cancellationToken);
                conversationStore.MarkContactIntentSent(intent.Id, DateTimeOffset.UtcNow);
            }
            catch (HttpRequestException exception)
            {
                RecordDeliveryFailure(intent, exception.GetType().Name);
            }
            catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                RecordDeliveryFailure(intent, exception.GetType().Name);
            }
        }
    }

    private void RecordDeliveryFailure(PendingContactIntent intent, string errorType)
    {
        var attemptedAt = DateTimeOffset.UtcNow;
        var delayMinutes = Math.Min(60, 1 << Math.Min(intent.AttemptCount, 5));
        conversationStore.MarkContactIntentFailed(
            intent.Id,
            attemptedAt.AddMinutes(delayMinutes),
            attemptedAt);
        logger.LogWarning(
            "Contact notification {ContactIntentId} failed with {ErrorType}; retry scheduled.",
            intent.Id,
            errorType);
    }
}
