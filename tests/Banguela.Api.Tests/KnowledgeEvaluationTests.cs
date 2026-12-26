using System.Text.Json;
using Banguela.Api.Contracts;
using Banguela.Api.Knowledge;
using Banguela.Api.Rag;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Banguela.Api.Tests;

public sealed class KnowledgeEvaluationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly QuestionAnalyzer _analyzer;
    private readonly HybridKnowledgeSearch _search;

    public KnowledgeEvaluationTests(WebApplicationFactory<Program> factory)
    {
        _analyzer = factory.Services.GetRequiredService<QuestionAnalyzer>();
        _search = factory.Services.GetRequiredService<HybridKnowledgeSearch>();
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
}
