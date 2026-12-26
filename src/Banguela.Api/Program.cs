using System.Text.Json;
using System.Text.Json.Serialization;
using Banguela.Api.Chat;
using Banguela.Api.Contracts;
using Banguela.Api.Knowledge;
using Banguela.Api.Rag;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddSingleton<KnowledgeBase>();
builder.Services.AddSingleton<QuestionAnalyzer>();
builder.Services.AddSingleton<HybridKnowledgeSearch>();
builder.Services.AddSingleton<IChatAnswerService, ChatAnswerService>();

var app = builder.Build();
app.Services.GetRequiredService<IChatAnswerService>();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () =>
        Results.Ok(new HealthResponse("ok", "banguela-api", "1.0.0")))
    .WithName("GetHealth")
    .WithSummary("Check whether the Banguela API is available")
    .WithDescription("Returns public service metadata only; it does not expose internal state.")
    .Produces<HealthResponse>();

app.MapPost("/api/v1/chat", (ChatRequest request, IChatAnswerService chatService) =>
    {
        var errors = ChatRequestValidator.Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        return Results.Ok(chatService.Respond(request));
    })
    .WithName("CreateChatReply")
    .WithSummary("Get an answer from Banguela")
    .WithDescription("Retrieves an answer grounded only in approved knowledge and returns widget suggestions and an optional page action.")
    .Produces<ChatResponse>()
    .ProducesValidationProblem();

app.Run();

public partial class Program;
