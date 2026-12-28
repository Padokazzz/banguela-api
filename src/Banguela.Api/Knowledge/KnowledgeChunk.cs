namespace Banguela.Api.Knowledge;

public sealed record KnowledgeChunk(
    string Id,
    string Title,
    string Content,
    string Answer,
    string AnswerEn,
    string Source,
    string Type,
    string? ProjectId,
    string Visibility,
    DateOnly UpdatedAt,
    string Trust,
    string[] Tags,
    string[] Aliases,
    string[] Suggestions,
    string? Repository = null,
    string? RepositoryPath = null,
    string? CommitSha = null,
    string? PublicUrl = null,
    string? Language = null,
    string? License = null,
    int? Priority = null);
