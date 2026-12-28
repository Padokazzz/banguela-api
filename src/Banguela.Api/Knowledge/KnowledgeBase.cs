using System.Text.Json;
using System.Text.RegularExpressions;

namespace Banguela.Api.Knowledge;

public sealed class KnowledgeBase
{
    public KnowledgeBase(IWebHostEnvironment environment)
    {
        var corePath = FindKnowledgeFile(environment, "knowledge.json")
                       ?? throw new FileNotFoundException("Approved knowledge file was not found.");
        var githubDocsPath = FindKnowledgeFile(environment, Path.Combine("github", "github-docs.json"));
        var allowlistPath = FindKnowledgeFile(environment, Path.Combine("github", "allowlist.json"));
        var denylistPath = FindKnowledgeFile(environment, Path.Combine("github", "denylist.json"));
        var serializerOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var chunks = DeserializeChunks(File.ReadAllText(corePath), serializerOptions).ToList();
        if (githubDocsPath is not null)
        {
            if (allowlistPath is null || denylistPath is null)
            {
                throw new FileNotFoundException("GitHub repository allowlist or denylist was not found.");
            }

            using var allowlistDocument = JsonDocument.Parse(File.ReadAllText(allowlistPath));
            using var denylistDocument = JsonDocument.Parse(File.ReadAllText(denylistPath));
            var allowedRepositories = allowlistDocument
                .RootElement
                .EnumerateArray()
                .ToDictionary(
                    repository => repository.GetProperty("fullName").GetString()
                                  ?? throw new InvalidDataException("A GitHub allowlist entry has no repository name."),
                    repository => new RepositoryAuthorization(
                        ReadStringArray(repository, "allowedPathPatterns"),
                        ReadStringArray(repository, "excludedPathPatterns")),
                    StringComparer.Ordinal);
            var excludedPathPatterns = ReadStringArray(denylistDocument.RootElement, "excludedPathPatterns");
            var allowedCodeExtensions = ReadStringArray(denylistDocument.RootElement, "allowedCodeExtensions");
            var allowedExtensionlessFiles = ReadStringArray(denylistDocument.RootElement, "allowedExtensionlessFiles");
            var githubChunks = DeserializeChunks(File.ReadAllText(githubDocsPath), serializerOptions);
            var maximumCodeChunks = denylistDocument.RootElement.GetProperty("maxCodeChunksTotal").GetInt32();
            if (githubChunks.Count(chunk => chunk.Type == "github-code") > maximumCodeChunks)
            {
                throw new InvalidDataException("The GitHub knowledge index exceeds its configured code chunk limit.");
            }

            if (githubChunks.Any(chunk => chunk.Trust != "public-repository"
                                          || chunk.Repository is null
                                          || !allowedRepositories.TryGetValue(chunk.Repository, out var authorization)
                                          || !IsSafePublicRepositoryChunk(
                                              chunk,
                                              authorization,
                                              excludedPathPatterns,
                                              allowedCodeExtensions,
                                              allowedExtensionlessFiles)))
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

    private static string[] ReadStringArray(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var property)
            || property.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"GitHub source policy is missing {propertyName}.");
        }

        return property.EnumerateArray()
            .Select(item => item.GetString()
                             ?? throw new InvalidDataException($"GitHub source policy has an invalid {propertyName} value."))
            .ToArray();
    }

    private static bool IsSafePublicRepositoryChunk(
        KnowledgeChunk chunk,
        RepositoryAuthorization authorization,
        IReadOnlyList<string> globalExcludedPatterns,
        IReadOnlyList<string> allowedCodeExtensions,
        IReadOnlyList<string> allowedExtensionlessFiles)
    {
        if (chunk.Repository is null
            || chunk.RepositoryPath is null
            || chunk.CommitSha is null
            || chunk.PublicUrl is null
            || string.IsNullOrWhiteSpace(chunk.Symbol)
            || !System.Text.RegularExpressions.Regex.IsMatch(chunk.CommitSha, "^[a-f0-9]{40}$")
            || chunk.RepositoryPath.StartsWith("/", StringComparison.Ordinal)
            || chunk.RepositoryPath.Split('/').Any(part => part is "" or "." or "..")
            || !IsAllowedRepositoryPath(
                chunk.RepositoryPath,
                authorization,
                globalExcludedPatterns,
                allowedCodeExtensions,
                allowedExtensionlessFiles)
            || chunk.Type is not ("github-doc" or "github-code")
            || chunk.Type == "github-code"
            && (string.IsNullOrWhiteSpace(chunk.Language) || chunk.LineNumber is null or < 1)
            || chunk.Visibility is not ("chat-and-page" or "chat-only")
            || chunk.Visibility == "chat-only" && chunk.Type != "github-doc")
        {
            return false;
        }

        if (!Uri.TryCreate(chunk.PublicUrl, UriKind.Absolute, out var publicUrl)
            || publicUrl.Scheme != Uri.UriSchemeHttps
            || publicUrl.Host != "github.com")
        {
            return false;
        }

        var expectedPath = $"/{chunk.Repository}/blob/{chunk.CommitSha}/{chunk.RepositoryPath}";
        return string.Equals(
            Uri.UnescapeDataString(publicUrl.AbsolutePath),
            expectedPath,
            StringComparison.Ordinal);
    }

    private static bool IsAllowedRepositoryPath(
        string path,
        RepositoryAuthorization authorization,
        IReadOnlyList<string> globalExcludedPatterns,
        IReadOnlyList<string> allowedCodeExtensions,
        IReadOnlyList<string> allowedExtensionlessFiles)
    {
        if (globalExcludedPatterns.Concat(authorization.ExcludedPathPatterns)
            .Any(pattern => PathMatchesPattern(path, pattern)))
        {
            return false;
        }

        if (!authorization.AllowedPathPatterns.Any(pattern => PathMatchesPattern(path, pattern)))
        {
            return false;
        }

        var explicitlyNamed = authorization.AllowedPathPatterns.Contains(path, StringComparer.Ordinal);
        var extension = Path.GetExtension(path);
        return explicitlyNamed
               || allowedCodeExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
               || allowedExtensionlessFiles.Contains(Path.GetFileName(path), StringComparer.Ordinal);
    }

    private static bool PathMatchesPattern(string path, string pattern)
    {
        var expression = new System.Text.StringBuilder("^");
        for (var index = 0; index < pattern.Length;)
        {
            if (pattern.AsSpan(index).StartsWith("**/"))
            {
                expression.Append("(?:.*/)?");
                index += 3;
            }
            else if (pattern.AsSpan(index).StartsWith("**"))
            {
                expression.Append(".*");
                index += 2;
            }
            else if (pattern[index] == '*')
            {
                expression.Append("[^/]*");
                index++;
            }
            else if (pattern[index] == '?')
            {
                expression.Append("[^/]");
                index++;
            }
            else
            {
                expression.Append(Regex.Escape(pattern[index].ToString()));
                index++;
            }
        }

        expression.Append('$');
        return Regex.IsMatch(path, expression.ToString(), RegexOptions.CultureInvariant);
    }

    private sealed record RepositoryAuthorization(
        string[] AllowedPathPatterns,
        string[] ExcludedPathPatterns);
}
