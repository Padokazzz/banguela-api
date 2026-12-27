using System.Text.Json;
using System.Text.Json.Serialization;
using Banguela.Api.Chat;
using Banguela.Api.Contact;
using Banguela.Api.Contracts;
using Banguela.Api.Data;
using Banguela.Api.Games;
using Banguela.Api.Knowledge;
using Banguela.Api.Middleware;
using Banguela.Api.Rag;
using Banguela.Api.Security;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16 * 1024);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<SessionCapacityExceptionHandler>();
var trustedProxies = (builder.Configuration["BANGUELA_TRUSTED_PROXIES"] ?? string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
if (trustedProxies.Any(address => !System.Net.IPAddress.TryParse(address, out _)))
{
    throw new InvalidOperationException("BANGUELA_TRUSTED_PROXIES must contain valid IP addresses.");
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var address in trustedProxies)
    {
        options.KnownProxies.Add(System.Net.IPAddress.Parse(address));
    }
});
builder.Services.AddCors();
builder.Services.AddSingleton<IConfigureOptions<CorsOptions>, PortfolioCorsPolicySetup>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Logging.AddFilter("System.Net.Http.HttpClient.TelegramContact", LogLevel.None);
builder.Services.AddSingleton<KnowledgeBase>();
builder.Services.AddSingleton<IConversationStore, SqliteConversationStore>();
builder.Services.AddSingleton<IRequestRateLimiter, InMemoryRequestRateLimiter>();
builder.Services.AddHttpClient("TelegramContact", client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddSingleton<IContactNotifier>(services =>
    new TelegramContactNotifier(
        services.GetRequiredService<IHttpClientFactory>().CreateClient("TelegramContact"),
        services.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<IContactIntentService, ContactIntentService>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddSingleton<GameService>();
builder.Services.AddSingleton<BalloonService>();
builder.Services.AddSingleton<QuestionAnalyzer>();
builder.Services.AddSingleton<HybridKnowledgeSearch>();
builder.Services.AddSingleton<IChatAnswerService, ChatAnswerService>();
builder.Services.AddHostedService<ContactNotificationWorker>();
builder.Services.AddHostedService<DataRetentionWorker>();

var app = builder.Build();
app.Services.GetRequiredService<IConversationStore>();
app.Services.GetRequiredService<IChatAnswerService>();
app.Services.GetRequiredService<BalloonService>();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseForwardedHeaders();
app.UseRouting();
app.UseCors("portfolio");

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

app.MapPost("/api/v1/chat", (
        ChatRequest request,
        HttpContext httpContext,
        IChatAnswerService chatService,
        IRequestRateLimiter rateLimiter) =>
    {
        var errors = ChatRequestValidator.Validate(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var rateLimit = RateLimitResponse.Check(httpContext, rateLimiter, request.SessionId!);
        if (rateLimit is not null)
        {
            return rateLimit;
        }

        return Results.Ok(chatService.Respond(request));
    })
    .WithName("CreateChatReply")
    .WithSummary("Get an answer from Banguela")
    .WithDescription("Retrieves an answer grounded only in approved knowledge and returns widget suggestions and an optional page action.")
    .Produces<ChatResponse>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status429TooManyRequests)
    .Produces(StatusCodes.Status503ServiceUnavailable);

app.MapPost("/api/v1/balloon", (
        BalloonRequest request,
        HttpContext httpContext,
        BalloonService balloons,
        IRequestRateLimiter rateLimiter) =>
    {
        var errors = ChatRequestValidator.ValidateSessionAndContext(request.SessionId, request.Context);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var rateLimit = RateLimitResponse.Check(httpContext, rateLimiter, request.SessionId!);
        if (rateLimit is not null)
        {
            return rateLimit;
        }

        return Results.Ok(balloons.GetBalloon(request));
    })
    .WithName("GetContextualBalloon")
    .WithSummary("Get an approved contextual balloon")
    .WithDescription("Returns a short balloon for the page context. The widget controls display timing and visibility.")
    .Produces<BalloonResponse>()
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status429TooManyRequests)
    .Produces(StatusCodes.Status503ServiceUnavailable);

app.MapPost("/api/v1/contact-intent", (
        ContactIntentRequest request,
        HttpContext httpContext,
        IContactIntentService contactIntents,
        IRequestRateLimiter rateLimiter) =>
    {
        var errors = ChatRequestValidator.ValidateContactIntent(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var rateLimit = RateLimitResponse.Check(httpContext, rateLimiter, request.SessionId!);
        if (rateLimit is not null)
        {
            return rateLimit;
        }

        return Results.Accepted(value: contactIntents.Enqueue(request.SessionId!, request.Category!));
    })
    .WithName("CreateContactIntent")
    .WithSummary("Queue an anonymous contact-interest notification")
    .WithDescription("Stores only a contact category and anonymous session hash. Telegram delivery is explicitly reported as pending until credentials are configured.")
    .Produces<ContactIntentResponse>(StatusCodes.Status202Accepted)
    .ProducesValidationProblem()
    .Produces(StatusCodes.Status429TooManyRequests);

app.Run();

public partial class Program;
