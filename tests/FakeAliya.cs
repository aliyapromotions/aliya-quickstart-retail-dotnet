using System.Net;
using System.Text;
using Aliya.Integration;
using InnovateSoftware.Promotions.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Shop.Tests;

/// <summary>Answers the SDK's calls from a list of canned answers, and remembers what was asked.</summary>
internal sealed class FakeAliya(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<string> Calls { get; } = [];

    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    public PromotionService Service(TimeSpan? quoteTimeout = null)
    {
        var client = new PromotionsClient(new HttpClient(this), new PromotionsClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"),
            ApiKey = "isp_test_fake",
            LifecycleRetries = 0,
        });
        var settings = Options.Create(new AliyaSettings { ApiKey = "isp_test_fake", QuoteTimeout = quoteTimeout ?? TimeSpan.FromSeconds(1.5) });
        return new PromotionService(client, settings, NullLogger<PromotionService>.Instance);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
        await Task.Yield();
        return answer(request);
    }

    /// <summary>A session answer with one discount of <paramref name="discount"/> on the line <c>line-1</c>.</summary>
    public static string Session(string id, long subtotal, long discount, int version = 1, string state = "open") => $$"""
        {
          "integrationId": "{{id}}", "state": "{{state}}", "version": {{version}},
          "totals": { "subtotal": {{subtotal}}, "discount": {{discount}}, "total": {{subtotal - discount}} },
          "items": [ { "ref": "line-1", "subtotal": {{subtotal}}, "discount": {{discount}}, "total": {{subtotal - discount}} } ],
          "effects": [ { "type": "discountItems", "itemRef": "line-1", "amount": {{discount}}, "campaignId": "c1", "ruleId": "r1", "label": "Shoe sale 20%" } ],
          "coupons": [], "messages": []
        }
        """;
}
