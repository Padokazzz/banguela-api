using System.Text.Json;

namespace Banguela.Api.Knowledge;

public sealed class KnowledgeBase
{
    public KnowledgeBase(IWebHostEnvironment environment)
    {
        var candidates = new[]
        {
            Path.Combine(environment.ContentRootPath, "knowledge", "knowledge.json"),
            Path.Combine(AppContext.BaseDirectory, "knowledge", "knowledge.json")
        };
        var path = candidates.FirstOrDefault(File.Exists)
                   ?? throw new FileNotFoundException("Approved knowledge file was not found.");
        var json = File.ReadAllText(path);
        Chunks = JsonSerializer.Deserialize<KnowledgeChunk[]>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }) ?? throw new InvalidDataException("The knowledge base is empty.");

        if (Chunks.Count == 0 || Chunks.Any(chunk =>
                string.IsNullOrWhiteSpace(chunk.Id)
                || string.IsNullOrWhiteSpace(chunk.Content)
                || string.IsNullOrWhiteSpace(chunk.Answer)
                || string.IsNullOrWhiteSpace(chunk.Source)
                || string.IsNullOrWhiteSpace(chunk.Trust)))
        {
            throw new InvalidDataException("The knowledge base contains an incomplete chunk.");
        }

        if (Chunks.Select(chunk => chunk.Id).Distinct(StringComparer.Ordinal).Count() != Chunks.Count)
        {
            throw new InvalidDataException("The knowledge base contains duplicate chunk identifiers.");
        }

        if (Chunks.Any(chunk => chunk.Visibility is not ("chat-and-page" or "chat-only" or "internal-rule")))
        {
            throw new InvalidDataException("The knowledge base contains an unsupported visibility value.");
        }
    }

    public IReadOnlyList<KnowledgeChunk> Chunks { get; }
}
