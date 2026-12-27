using Banguela.Api.Chat;
using Banguela.Api.Contracts;
using Banguela.Api.Data;

namespace Banguela.Api.Contact;

public sealed class ContactIntentService(
    IConversationStore conversationStore,
    IContactNotifier notifier) : IContactIntentService
{
    public ContactIntentResponse Enqueue(string sessionId, string category)
    {
        var createdAt = DateTimeOffset.UtcNow;
        var id = conversationStore.CreateContactIntent(
            SessionKeyHasher.Hash(sessionId),
            category,
            notifier.IsConfigured,
            createdAt);

        return new ContactIntentResponse(
            id,
            notifier.IsConfigured ? "queued" : "pendingConfiguration",
            createdAt);
    }
}
