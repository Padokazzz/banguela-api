using System.Text.Json;
using System.Text.Json.Serialization;
using Banguela.Api.Chat;
using Banguela.Api.Contracts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", () =>
        Results.Ok(new HealthResponse("ok", "banguela-api", "1.0.0")))
    .WithName("GetHealth")
    .Produces<HealthResponse>();

app.MapPost("/api/v1/chat", (ChatRequest request) =>
    {
        var errors = ChatRequestValidator.Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        return Results.Ok(ChatResponse.Initial);
    })
    .WithName("CreateChatReply")
    .Produces<ChatResponse>()
    .ProducesValidationProblem();

app.Run();

public partial class Program;
