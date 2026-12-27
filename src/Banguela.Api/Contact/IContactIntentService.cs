using Banguela.Api.Contracts;

namespace Banguela.Api.Contact;

public interface IContactIntentService
{
    ContactIntentResponse Enqueue(string sessionId, string category);
}

public interface IContactNotifier
{
    bool IsConfigured { get; }

    Task NotifyAsync(ContactIntentNotice notice, CancellationToken cancellationToken);
}

public sealed record ContactIntentNotice(long Id, string Category, DateTimeOffset CreatedAt);
