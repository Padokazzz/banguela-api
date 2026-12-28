using System.Text.Json;
using Banguela.Api.Contracts;
using Banguela.Api.Knowledge;
using Banguela.Api.Rag;
using Microsoft.Extensions.DependencyInjection;

namespace Banguela.Api.Tests;

public sealed class KnowledgeEvaluationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly QuestionAnalyzer _analyzer;
    private readonly HybridKnowledgeSearch _search;
    private readonly KnowledgeBase _knowledgeBase;

    public KnowledgeEvaluationTests(TestWebApplicationFactory factory)
    {
        _analyzer = factory.Services.GetRequiredService<QuestionAnalyzer>();
        _search = factory.Services.GetRequiredService<HybridKnowledgeSearch>();
        _knowledgeBase = factory.Services.GetRequiredService<KnowledgeBase>();
    }

    [Fact]
    public void Approved_evaluation_questions_retrieve_the_expected_chunks()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "rag", "evaluation-questions.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));

        foreach (var testCase in document.RootElement.EnumerateArray())
        {
            var questionText = testCase.GetProperty("question").GetString()!;
            var locale = testCase.GetProperty("locale").GetString()!;
            var request = new ChatRequest("evaluation-session", questionText, locale);
            var analyzed = _analyzer.Analyze(request, []);
            var results = _search.Search(analyzed, request, 5);
            var actualIds = results.Select(result => result.Chunk.Id).ToHashSet(StringComparer.Ordinal);

            foreach (var expectedId in testCase.GetProperty("expectedChunkIds").EnumerateArray()
                         .Select(value => value.GetString()!))
            {
                Assert.True(
                    actualIds.Contains(expectedId),
                    $"Expected chunk '{expectedId}' for question '{questionText}', got: {string.Join(", ", actualIds)}");
            }
        }
    }

    [Fact]
    public void Internal_compensation_fact_is_not_searchable_without_direct_salary_intent()
    {
        var request = new ChatRequest("evaluation-session", "Quem é Leonardo?", "pt-BR");
        var analyzed = _analyzer.Analyze(request, []);
        var results = _search.Search(analyzed, request);

        Assert.DoesNotContain(results, result => result.Chunk.Id == "profile:salary");
    }

    [Fact]
    public void Chat_only_chunks_are_excluded_when_the_caller_marks_them_unavailable()
    {
        var request = new ChatRequest("evaluation-session", "história do Banguela", "pt-BR");
        var analyzed = _analyzer.Analyze(request, ["story:rescue", "story:care", "story:goodbye"]);
        var results = _search.Search(analyzed, request);

        Assert.DoesNotContain(results, result => result.Chunk.Visibility == "chat-only");
    }

    [Fact]
    public void Chat_only_chunks_are_available_only_for_story_questions()
    {
        var projectQuestion = _analyzer.Analyze(
            new ChatRequest("evaluation-session", "Como funciona o projeto do Banguela?", "pt-BR"),
            []);
        var storyQuestion = _analyzer.Analyze(
            new ChatRequest("evaluation-session", "Me conta a história do Banguela.", "pt-BR"),
            []);

        Assert.DoesNotContain(projectQuestion.AllowedChunks, chunk => chunk.Visibility == "chat-only");
        Assert.Contains(storyQuestion.AllowedChunks, chunk => chunk.Id == "story:rescue");
    }

    [Fact]
    public void Repository_chunks_are_public_allowlisted_and_commit_pinned()
    {
        var allowlistPath = Path.Combine(AppContext.BaseDirectory, "knowledge", "github", "allowlist.json");
        using var allowlistDocument = JsonDocument.Parse(File.ReadAllText(allowlistPath));
        var allowedRepositories = allowlistDocument.RootElement
            .EnumerateArray()
            .Select(repository => repository.GetProperty("fullName").GetString())
            .ToHashSet(StringComparer.Ordinal);
        var repositoryChunks = _knowledgeBase.Chunks
            .Where(chunk => chunk.Trust == "public-repository")
            .ToArray();
        var denylistPath = Path.Combine(AppContext.BaseDirectory, "knowledge", "github", "denylist.json");
        using var denylistDocument = JsonDocument.Parse(File.ReadAllText(denylistPath));
        var maximumCodeChunks = denylistDocument.RootElement.GetProperty("maxCodeChunksTotal").GetInt32();

        Assert.NotEmpty(repositoryChunks);
        Assert.True(
            repositoryChunks.Count(chunk => chunk.Type == "github-code") <= maximumCodeChunks,
            $"Expected no more than {maximumCodeChunks} public code chunks.");
        foreach (var chunk in repositoryChunks)
        {
            Assert.Contains(chunk.Repository, allowedRepositories);
            Assert.Contains(chunk.Type, new[] { "github-doc", "github-code" });
            Assert.Equal("chat-and-page", chunk.Visibility);
            Assert.Matches("^[a-f0-9]{40}$", chunk.CommitSha!);
            Assert.StartsWith($"https://github.com/{chunk.Repository}/blob/{chunk.CommitSha}/", chunk.PublicUrl);
            Assert.False(string.IsNullOrWhiteSpace(chunk.Symbol));
            if (chunk.Type == "github-code")
            {
                Assert.True(chunk.LineNumber > 0);
                Assert.False(string.IsNullOrWhiteSpace(chunk.Language));
            }
        }
    }

    [Fact]
    public void Public_repository_docs_are_not_used_to_answer_protected_profile_facts()
    {
        var request = new ChatRequest("evaluation-session", "Qual a pretensão salarial?", "pt-BR");
        var analyzed = _analyzer.Analyze(request, []);

        Assert.DoesNotContain(analyzed.AllowedChunks, chunk => chunk.Trust == "public-repository");
        Assert.Contains(analyzed.AllowedChunks, chunk => chunk.Id == "profile:salary");
    }

    [Fact]
    public void Direct_salary_question_retrieves_only_the_approved_salary_chunk()
    {
        var request = new ChatRequest("evaluation-session", "Quanto ele cobra?", "pt-BR");
        var analyzed = _analyzer.Analyze(request, []);
        var results = _search.Search(analyzed, request);

        Assert.Equal(QuestionIntent.Salary, analyzed.Intent);
        Assert.Collection(analyzed.AllowedChunks, chunk => Assert.Equal("profile:salary", chunk.Id));
        Assert.Contains(results, result => result.Chunk.Id == "profile:salary");
    }

    [Fact]
    public void Public_repository_docs_can_be_retrieved_for_a_project_question()
    {
        var request = new ChatRequest("evaluation-session", "Como funciona a arquitetura do FinTrack?", "pt-BR");
        var analyzed = _analyzer.Analyze(request, []);
        var results = _search.Search(analyzed, request);

        Assert.Contains(
            results,
            result => result.Chunk.Trust == "public-repository"
                     && result.Chunk.Repository == "Padokazzz/FinTrack");
    }
}
