using System.Net;
using System.Text.Json;
using Banguela.Api.Contact;
using Microsoft.Extensions.Configuration;

namespace Banguela.Api.Tests;

public sealed class TelegramContactNotifierTests
{
    [Fact]
    public async Task Telegram_message_contains_only_the_contact_category_and_timestamp()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BANGUELA_TELEGRAM_BOT_TOKEN"] = "test-token",
                ["BANGUELA_TELEGRAM_CHAT_ID"] = "test-chat"
            })
            .Build();
        var handler = new CaptureHandler();
        using var client = new HttpClient(handler);
        var notifier = new TelegramContactNotifier(client, configuration);
        var createdAt = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);

        await notifier.NotifyAsync(new ContactIntentNotice(42, "job", createdAt), CancellationToken.None);

        Assert.Equal("POST", handler.Method);
        Assert.Equal("https://api.telegram.org/bottest-token/sendMessage", handler.RequestUri);
        using var body = JsonDocument.Parse(handler.Body!);
        Assert.Equal("test-chat", body.RootElement.GetProperty("chat_id").GetString());
        var text = body.RootElement.GetProperty("text").GetString()!;
        Assert.Contains("job", text, StringComparison.Ordinal);
        Assert.Contains(createdAt.ToString("O"), text, StringComparison.Ordinal);
        Assert.DoesNotContain("session", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ada", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Telegram_requires_both_credentials_or_neither()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["BANGUELA_TELEGRAM_BOT_TOKEN"] = "test-token"
            })
            .Build();
        using var client = new HttpClient(new CaptureHandler());

        Assert.Throws<InvalidOperationException>(() =>
            new TelegramContactNotifier(client, configuration));
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string? Method { get; private set; }
        public string? RequestUri { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method.Method;
            RequestUri = request.RequestUri?.ToString();
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
