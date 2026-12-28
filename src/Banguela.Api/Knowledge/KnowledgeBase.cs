using System.Text.Json;

namespace Banguela.Api.Knowledge;

public sealed class KnowledgeBase
{
    public KnowledgeBase(IWebHostEnvironment environment)
    {
        var corePath = FindKnowledgeFile(environment, "knowledge.json")
                       ?? throw new FileNotFoundException("Approved knowledge file was not found.");
        var githubDocsPath = FindKnowledgeFile(environment, Path.Combine("github", "github-docs.json"));
        var allowlistPath = FindKnowledgeFile(environment, Path.Combine("github", "allowlist.json"));
        var serializerOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var chunks = DeserializeChunks(File.ReadAllText(corePath), serializerOptions).ToList();
        if (githubDocsPath is not null)
        {
            if (allowlistPath is null)
            {
                throw new FileNotFoundException("GitHub repository allowlist was not found.");
            }

            using var allowlistDocument = JsonDocument.Parse(File.ReadAllText(allowlistPath));
            var allowedRepositories = allowlistDocument
                .RootElement
                .EnumerateArray()
                .Select(repository => repository.GetProperty("fullName").GetString())
                .Where(repository => repository is not null)
                .ToHashSet(StringComparer.Ordinal);
            var githubChunks = DeserializeChunks(File.ReadAllText(githubDocsPath), serializerOptions);
            if (githubChunks.Any(chunk => chunk.Trust != "public-repository"
                                          || chunk.Repository is null
                                          || !allowedRepositories.Contains(chunk.Repository)
                                          || !IsSafePublicRepositoryChunk(chunk)))
            {
                throw new InvalidDataException("The GitHub knowledge index contains a source outside the public allowlist.");
            }

            chunks.AddRange(githubChunks);
        }

        Chunks = chunks;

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

    private static string? FindKnowledgeFile(IWebHostEnvironment environment, string fileName)
    {
        var relativePath = Path.Combine("knowledge", fileName);
        var candidates = new[]
        {
            Path.Combine(environment.ContentRootPath, relativePath),
            Path.Combine(AppContext.BaseDirectory, relativePath)
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static KnowledgeChunk[] DeserializeChunks(string json, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<KnowledgeChunk[]>(json, options)
        ?? throw new InvalidDataException("A knowledge file is empty or invalid.");

    private static bool IsSafePublicRepositoryChunk(KnowledgeChunk chunk)
    {
        if (chunk.Repository is null
            || chunk.RepositoryPath is null
            || chunk.CommitSha is null
            || chunk.PublicUrl is null
            || !System.Text.RegularExpressions.Regex.IsMatch(chunk.CommitSha, "^[a-f0-9]{40}$")
            || !(string.Equals(chunk.RepositoryPath, "README.md", StringComparison.OrdinalIgnoreCase)
                 || chunk.RepositoryPath.StartsWith("docs/", StringComparison.OrdinalIgnoreCase)
                 && (chunk.RepositoryPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                     || chunk.RepositoryPath.EndsWith(".mdx", StringComparison.OrdinalIgnoreCase)))
            || chunk.RepositoryPath.Split('/').Any(part => part is "." or ".."))
        {
            return false;
        }

        return Uri.TryCreate(chunk.PublicUrl, UriKind.Absolute, out var publicUrl)
               && publicUrl.Scheme == Uri.UriSchemeHttps
               && publicUrl.Host == "github.com"
               && publicUrl.AbsolutePath.StartsWith($"/{chunk.Repository}/blob/{chunk.CommitSha}/", StringComparison.Ordinal);
    }
}
