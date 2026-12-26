using System.Text.Json;
using Banguela.Api.Contracts;

namespace Banguela.Api.Chat;

public sealed class BalloonService
{
    private readonly SessionStore _sessions;
    private readonly IReadOnlyList<BalloonOption> _options;

    public BalloonService(SessionStore sessions, IWebHostEnvironment environment)
    {
        _sessions = sessions;
        var candidates = new[]
        {
            Path.Combine(environment.ContentRootPath, "knowledge", "balloons.json"),
            Path.Combine(AppContext.BaseDirectory, "knowledge", "balloons.json")
        };
        var path = candidates.FirstOrDefault(File.Exists)
                   ?? throw new FileNotFoundException("Approved balloon content was not found.");
        _options = JsonSerializer.Deserialize<BalloonOption[]>(File.ReadAllText(path), new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException("The balloon content is empty.");

        if (_options.Count == 0 || _options.Any(option =>
                string.IsNullOrWhiteSpace(option.Id)
                || string.IsNullOrWhiteSpace(option.Text)
                || string.IsNullOrWhiteSpace(option.Message)
                || option.Visibility != "chat-and-page"))
        {
            throw new InvalidDataException("The balloon content contains an invalid or non-public option.");
        }
    }

    public BalloonResponse GetBalloon(BalloonRequest request)
    {
        var session = _sessions.GetOrCreate(request.SessionId!);
        var matches = SelectForContext(request.Context).ToArray();
        if (matches.Length == 0)
        {
            throw new InvalidOperationException("No approved balloon matches the requested page context.");
        }

        var index = _sessions.NextBalloonIndex(session) % matches.Length;
        var selected = matches[index];
        return new BalloonResponse(selected.Text, selected.Message, selected.Mood);
    }

    private IEnumerable<BalloonOption> SelectForContext(PageContext? context)
    {
        if (context?.ProjectId is not null)
        {
            var projectMatches = _options
                .Where(option => string.Equals(option.ProjectId, context.ProjectId, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (projectMatches.Length > 0)
            {
                return projectMatches;
            }
        }

        if (context?.Section is not null)
        {
            var sectionMatches = _options
                .Where(option => string.Equals(option.Section, context.Section, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (sectionMatches.Length > 0)
            {
                return sectionMatches;
            }
        }

        return _options.Where(option => option.ProjectId is null && option.Section is null);
    }
}
