using Banguela.Api.Contracts;

namespace Banguela.Api.Chat;

public static class ChatRequestValidator
{
    public static Dictionary<string, string[]> Validate(ChatRequest request)
    {
        var errors = ValidateSessionAndContext(request.SessionId, request.Context);
        AddErrorIf(
            errors,
            "message",
            string.IsNullOrWhiteSpace(request.Message),
            "message is required.");
        AddErrorIf(
            errors,
            "message",
            request.Message?.Length > 500,
            "message must be 500 characters or fewer.");
        AddErrorIf(
            errors,
            "locale",
            request.Locale?.Length > 16,
            "locale must be 16 characters or fewer.");

        return errors;
    }

    public static Dictionary<string, string[]> ValidateSessionAndContext(string? sessionId, PageContext? context)
    {
        var errors = new Dictionary<string, string[]>();
        AddErrorIf(
            errors,
            "sessionId",
            string.IsNullOrWhiteSpace(sessionId),
            "sessionId is required.");
        AddErrorIf(
            errors,
            "sessionId",
            sessionId?.Length > 128,
            "sessionId must be 128 characters or fewer.");

        if (context is not null)
        {
            AddErrorIf(errors, "context.section", context.Section?.Length > 64, "section must be 64 characters or fewer.");
            AddErrorIf(errors, "context.projectId", context.ProjectId?.Length > 64, "projectId must be 64 characters or fewer.");
            AddErrorIf(errors, "context.path", context.Path?.Length > 256, "path must be 256 characters or fewer.");
            AddErrorIf(errors, "context.referrer", context.Referrer?.Length > 128, "referrer must be 128 characters or fewer.");
        }

        return errors;
    }

    public static Dictionary<string, string[]> ValidateContactIntent(ContactIntentRequest request)
    {
        var errors = ValidateSessionAndContext(request.SessionId, null);
        AddErrorIf(
            errors,
            "category",
            request.Category is not ("job" or "project" or "partnership" or "general"),
            "category must be job, project, partnership, or general.");
        return errors;
    }

    private static void AddErrorIf(
        IDictionary<string, string[]> errors,
        string key,
        bool? condition,
        string message)
    {
        if (condition is not true)
        {
            return;
        }

        errors[key] = errors.TryGetValue(key, out var existing)
            ? [.. existing, message]
            : [message];
    }
}
