using System.Collections.Concurrent;
using System.Text.Json;
using InnovateSoftware.Promotions.Client;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aliya.Integration;

/// <summary>
/// Receives Aliya's webhooks: checks the signature on the raw body, skips an event it has seen (deliveries are at
/// least once) and answers 200 straight away. Make the endpoint in the admin (Webhooks), pointing at
/// <c>https://&lt;your shop&gt;/webhooks</c>, and set its secret as <c>ALIYA_WEBHOOK_SECRET</c>.
/// </summary>
public sealed class WebhookInbox(IOptions<AliyaSettings> options, ILogger<WebhookInbox> logger)
{
    /// <summary>A delivery is a few kilobytes; anything far larger is not one of Aliya's.</summary>
    public const int MaxBodyBytes = 256 * 1024;

    private const int Remembered = 5000;
    private readonly ConcurrentDictionary<string, byte> seen = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> order = new();

    /// <summary>Called once per new event. Do the work in the background if it is slow: Aliya waits for the answer.</summary>
    public event Func<WebhookEvent, Task>? Received;

    public async Task<IResult> ReceiveAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (options.Value.WebhookSecret is not { Length: > 0 } secret)
        {
            return Results.NotFound();
        }

        using var body = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (body.Length + read > MaxBodyBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            body.Write(buffer, 0, read);
        }

        WebhookEvent received;
        try
        {
            received = Webhooks.ReadEvent(body.ToArray(), request.Headers[Webhooks.SignatureHeader], secret);
        }
        catch (Exception e) when (e is WebhookSignatureException or JsonException)
        {
            logger.LogWarning("A webhook was refused: {Reason}", e.Message);
            return Results.BadRequest();
        }

        if (seen.TryAdd(received.Id, 0))
        {
            order.Enqueue(received.Id);
            while (order.Count > Remembered && order.TryDequeue(out var old))
            {
                seen.TryRemove(old, out _);
            }

            logger.LogInformation("Webhook {Type} ({Id})", received.Type, received.Id);
            if (Received is { } handler)
            {
                await handler(received);
            }
        }

        return Results.Ok();
    }
}

public static class WebhookEndpointExtensions
{
    /// <summary>Maps <c>POST {pattern}</c> to the <see cref="WebhookInbox"/>.</summary>
    public static IEndpointConventionBuilder MapAliyaWebhooks(this IEndpointRouteBuilder endpoints, string pattern = "/webhooks") =>
        endpoints.MapPost(pattern, (HttpRequest request, WebhookInbox inbox, CancellationToken cancellationToken) => inbox.ReceiveAsync(request, cancellationToken));
}
