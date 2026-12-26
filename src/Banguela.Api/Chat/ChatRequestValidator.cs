using Banguela.Api.Contracts;

namespace Banguela.Api.Chat;

public static class ChatRequestValidator
{
    public static Dictionary<string, string[]> Validate(ChatRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        AddErrorIf(
            errors,
            "sessionId",
            string.IsNullOrWhiteSpace(request.SessionId),
            "sessionId is required.");
        AddErrorIf(
            errors,
            "sessionId",
            request.SessionId?.Length > 128,
            "sessionId must be 128 characters or fewer.");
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

        if (request.Context is { } context)
        {
            AddErrorIf(errors, "context.section", context.Section?.Length > 64, "section must be 64 characters or fewer.");
            AddErrorIf(errors, "context.projectId", context.ProjectId?.Length > 64, "projectId must be 64 characters or fewer.");
            AddErrorIf(errors, "context.path", context.Path?.Length > 256, "path must be 256 characters or fewer.");
            AddErrorIf(errors, "context.referrer", context.Referrer?.Length > 128, "referrer must be 128 characters or fewer.");
        }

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
