using Banguela.Api.Contracts;
using Banguela.Api.Knowledge;
using Microsoft.Data.Sqlite;

namespace Banguela.Api.Rag;

public sealed class HybridKnowledgeSearch : IDisposable
{
    private const int CandidateLimit = 20;
    private const float MinimumCharacterSimilarity = 0.2f;
    private readonly object _sync = new();
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly IReadOnlyDictionary<string, KnowledgeChunk> _chunks;
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<uint, float>> _vectors;

    public HybridKnowledgeSearch(KnowledgeBase knowledgeBase)
    {
        _chunks = knowledgeBase.Chunks.ToDictionary(chunk => chunk.Id, StringComparer.Ordinal);
        _vectors = knowledgeBase.Chunks.ToDictionary(
            chunk => chunk.Id,
            chunk => CharacterNgramVectorizer.Create(SearchableText(chunk)),
            StringComparer.Ordinal);

        _connection.Open();
        CreateSearchIndex(knowledgeBase.Chunks);
    }

    public IReadOnlyList<KnowledgeSearchResult> Search(
        AnalyzedQuestion question,
        ChatRequest request,
        int limit = 5)
    {
        lock (_sync)
        {
            if (question.IsInjection || question.Tokens.Count == 0)
            {
                return [];
            }

            if (question.Intent == QuestionIntent.Salary)
            {
                var salary = question.AllowedChunks.SingleOrDefault(chunk => chunk.Id == "profile:salary");
                return salary is null
                    ? []
                    : [new KnowledgeSearchResult(salary, 1f, 1f, 1f)];
            }

            var allowedIds = question.AllowedChunks.Select(chunk => chunk.Id).ToHashSet(StringComparer.Ordinal);
            var queryVector = CharacterNgramVectorizer.Create(question.Normalized);
            var candidates = new Dictionary<string, Candidate>(StringComparer.Ordinal);
            AddLexicalCandidates(question, allowedIds, candidates);
            AddVectorCandidates(question, queryVector, allowedIds, candidates);

            return candidates.Values
                .Select(candidate => Score(candidate, question, request))
                .Where(result => result.Score >= 0.009f
                                 && (result.LexicalScore >= 0.05f || result.VectorSimilarity >= 0.38f))
                .OrderByDescending(result => result.Score)
                .ThenBy(result => result.Chunk.Id, StringComparer.Ordinal)
                .Take(limit)
                .ToArray();
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    private void CreateSearchIndex(IReadOnlyList<KnowledgeChunk> chunks)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = """
            CREATE VIRTUAL TABLE chunk_fts USING fts5(
                id UNINDEXED,
                title,
                content,
                tags,
                aliases,
                tokenize = 'unicode61 remove_diacritics 2'
            );
            """;
        command.ExecuteNonQuery();

        using var transaction = _connection.BeginTransaction();
        foreach (var chunk in chunks)
        {
            using var insert = _connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO chunk_fts (id, title, content, tags, aliases)
                VALUES ($id, $title, $content, $tags, $aliases);
                """;
            insert.Parameters.AddWithValue("$id", chunk.Id);
            insert.Parameters.AddWithValue("$title", chunk.Title);
            insert.Parameters.AddWithValue("$content", chunk.Content);
            insert.Parameters.AddWithValue("$tags", string.Join(' ', chunk.Tags));
            insert.Parameters.AddWithValue("$aliases", string.Join(' ', chunk.Aliases));
            insert.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private void AddLexicalCandidates(
        AnalyzedQuestion question,
        IReadOnlySet<string> allowedIds,
        IDictionary<string, Candidate> candidates)
    {
        var match = string.Join(
            " OR ",
            question.Tokens.Select(token => $"\"{token.Replace("\"", "\"\"")}\""));
        using var command = _connection.CreateCommand();
        command.CommandText = """
            SELECT id, bm25(chunk_fts, 0.0, 4.0, 1.0, 3.0, 3.0)
            FROM chunk_fts
            WHERE chunk_fts MATCH $query
            ORDER BY bm25(chunk_fts, 0.0, 4.0, 1.0, 3.0, 3.0);
            """;
        command.Parameters.AddWithValue("$query", match);

        using var reader = command.ExecuteReader();
        var rank = 0;
        while (reader.Read())
        {
            var id = reader.GetString(0);
            if (!allowedIds.Contains(id))
            {
                continue;
            }

            rank++;
            var candidate = GetCandidate(id, candidates);
            candidate.LexicalRank = rank;
            candidate.LexicalScore = 1f / (1f + MathF.Abs((float)reader.GetDouble(1)));
            if (rank == CandidateLimit)
            {
                break;
            }
        }
    }

    private void AddVectorCandidates(
        AnalyzedQuestion question,
        IReadOnlyDictionary<uint, float> queryVector,
        IReadOnlySet<string> allowedIds,
        IDictionary<string, Candidate> candidates)
    {
        var ranked = _vectors
            .Where(item => allowedIds.Contains(item.Key))
            .Select(item => (item.Key, Similarity: CharacterNgramVectorizer.CosineSimilarity(queryVector, item.Value)))
            .Where(item => item.Similarity >= MinimumCharacterSimilarity)
            .OrderByDescending(item => item.Similarity)
            .Take(CandidateLimit)
            .ToArray();

        for (var index = 0; index < ranked.Length; index++)
        {
            var candidate = GetCandidate(ranked[index].Key, candidates);
            candidate.VectorRank = index + 1;
            candidate.VectorSimilarity = ranked[index].Similarity;
        }
    }

    private KnowledgeSearchResult Score(
        Candidate candidate,
        AnalyzedQuestion question,
        ChatRequest request)
    {
        var chunk = _chunks[candidate.Id];
        var score = (ReciprocalRank(candidate.LexicalRank) * 0.65f
                     + ReciprocalRank(candidate.VectorRank) * 0.35f) * 2f;
        if (chunk.Trust == "public-repository")
        {
            score *= 0.4f + Math.Clamp((chunk.Priority ?? 80) / 100f, 0f, 1f) * 0.3f;
        }

        if (question.ProjectId is not null && chunk.ProjectId == question.ProjectId)
        {
            score += 0.012f;
        }

        if (request.Context?.ProjectId is not null
            && string.Equals(request.Context.ProjectId, chunk.ProjectId, StringComparison.OrdinalIgnoreCase))
        {
            score += 0.006f;
        }

        if (request.Context?.Section is not null
            && string.Equals(request.Context.Section, chunk.Type, StringComparison.OrdinalIgnoreCase))
        {
            score += 0.003f;
        }

        if (question.Intent == QuestionIntent.Story && chunk.Visibility == "chat-only")
        {
            score += 0.02f;
        }

        return new KnowledgeSearchResult(
            chunk,
            score,
            candidate.LexicalScore,
            candidate.VectorSimilarity);
    }

    private static float ReciprocalRank(int rank) =>
        rank == 0 ? 0 : 1f / (60f + rank);

    private static Candidate GetCandidate(string id, IDictionary<string, Candidate> candidates)
    {
        if (!candidates.TryGetValue(id, out var candidate))
        {
            candidate = new Candidate(id);
            candidates.Add(id, candidate);
        }

        return candidate;
    }

    private static string SearchableText(KnowledgeChunk chunk) =>
        string.Join(' ', [chunk.Title, chunk.Content, .. chunk.Tags, .. chunk.Aliases]);

    private sealed class Candidate(string id)
    {
        public string Id { get; } = id;
        public int LexicalRank { get; set; }
        public int VectorRank { get; set; }
        public float LexicalScore { get; set; }
        public float VectorSimilarity { get; set; }
    }
}

public sealed record KnowledgeSearchResult(
    KnowledgeChunk Chunk,
    float Score,
    float LexicalScore,
    float VectorSimilarity);
