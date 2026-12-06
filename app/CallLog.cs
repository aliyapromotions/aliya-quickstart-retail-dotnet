using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Shop;

/// <summary>The calls a browser's actions made to Aliya, newest last, for the panel at the bottom of the page.</summary>
public sealed class CallLog
{
    private const int Max = 100;
    private readonly List<CallEntry> calls = [];
    private readonly Lock gate = new();
    private int nextId = 1;

    public void Add(CallEntry entry)
    {
        lock (gate)
        {
            calls.Add(entry with { Id = nextId++ });
            if (calls.Count > Max)
            {
                calls.RemoveRange(0, calls.Count - Max);
            }
        }
    }

    public IReadOnlyList<CallEntry> Since(int after)
    {
        lock (gate)
        {
            return calls.Where(c => c.Id > after).ToList();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            calls.Clear();
        }
    }
}

public sealed record CallEntry(int Id, string Method, string Path, int Status, long Milliseconds, JsonNode? Request, JsonNode? Response, DateTimeOffset At);

/// <summary>
/// Records every call the SDK makes for the browser that caused it. The Authorization header (the API key) is never
/// recorded. Switch it off with <c>Shop:ShowCalls=false</c>; it is a learning aid, not part of the integration.
/// </summary>
public sealed class CallRecorder(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var browser = Browsers.Current(accessor.HttpContext);
        if (browser is null)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        var requestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var watch = Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            response = await base.SendAsync(request, cancellationToken);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            browser.Calls.Add(new CallEntry(0, request.Method.Method, request.RequestUri?.PathAndQuery ?? "", 0, watch.ElapsedMilliseconds, Parse(requestBody), JsonValue.Create(e.Message), DateTimeOffset.UtcNow));
            throw;
        }

        // Buffer the answer so the SDK can still read it.
        await response.Content.LoadIntoBufferAsync(cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        browser.Calls.Add(new CallEntry(0, request.Method.Method, request.RequestUri?.PathAndQuery ?? "", (int)response.StatusCode, watch.ElapsedMilliseconds, Parse(requestBody), Parse(responseBody), DateTimeOffset.UtcNow));
        return response;
    }

    private static JsonNode? Parse(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return JsonValue.Create(body);
        }
    }
}
