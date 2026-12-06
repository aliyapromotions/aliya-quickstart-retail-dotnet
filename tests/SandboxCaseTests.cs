using System.Text.Json;
using System.Text.Json.Nodes;
using Aliya.Integration;
using InnovateSoftware.Promotions.Client;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Shop.Tests;

/// <summary>
/// Runs the retail sample's test cases through the integration against your sandbox application: each case's cart
/// goes through <see cref="SessionMapper"/> and <see cref="PromotionService.QuoteAsync"/> (a dry run: nothing is saved
/// or spent), and the discounts must be the ones the case expects. Needs <c>ALIYA_API_KEY</c> of a sandbox made
/// with the retail sample; skipped without it. After you change the mapping, these tell you it still fits.
/// </summary>
public sealed class SandboxCaseTests
{
    private static readonly Lazy<JsonObject> Pack = new(() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "test-cases.json")))!.AsObject());

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var testCase in Pack.Value["cases"]!.AsArray())
        {
            data.Add((string)testCase!["id"]!);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_cart_gets_the_expected_discount(string id)
    {
        var key = Environment.GetEnvironmentVariable("ALIYA_API_KEY");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(key), "Set ALIYA_API_KEY to your sandbox application's key to run the sample's cases.");
        var ct = TestContext.Current.CancellationToken;
        var testCase = Pack.Value["cases"]!.AsArray().Single(c => (string?)c!["id"] == id)!;
        var session = testCase["session"]!;
        var profileId = (string?)session["profileId"];

        // Customers whose order history the sample makes with confirmed orders: tools/run-test-pack.cs sets those up.
        var seeded = Pack.Value["seed"]?["profiles"]?.AsArray().Select(p => (string?)p!["profileId"]).ToHashSet() ?? [];
        Assert.SkipWhen(profileId is not null && seeded.Contains(profileId), $"{id} needs {profileId}'s earlier orders.");

        var url = Environment.GetEnvironmentVariable("ALIYA_API_URL") is { Length: > 0 } u ? new Uri(u) : new AliyaSettings().ApiUrl;
        var client = new PromotionsClient(new HttpClient(), new PromotionsClientOptions { BaseAddress = url, ApiKey = key! });
        var application = await client.GetApplicationAsync(ct);
        Assert.SkipWhen(application.Environment != ApplicationEnvironment.Sandbox, "The key is not a sandbox application's.");
        var promotions = new PromotionService(client, Options.Create(new AliyaSettings { ApiUrl = url, ApiKey = key!, QuoteTimeout = TimeSpan.FromSeconds(15) }), NullLogger<PromotionService>.Instance);

        if (profileId is not null && testCase["profile"]?["attributes"]?["memberTier"] is { } tier)
        {
            await promotions.SaveCustomerAsync(profileId, (string?)tier, ct);
        }

        // The case's cart as the shop would build it. The sample is written in EUR; a sandbox in another currency has the same amounts.
        var cart = new CheckoutCart(
            application.Currency,
            (string)session["attributes"]!["channel"]!,
            session["items"]!.AsArray().Select(i => new CheckoutLine(
                (string)i!["ref"]!,
                (string)i["sku"]!,
                (int?)i["quantity"] ?? 1,
                (long)i["unitPrice"]!,
                (string)i["attributes"]!["category"]!,
                (string?)i["attributes"]!["brand"],
                (bool?)i["attributes"]!["onSale"] ?? false)).ToList(),
            profileId,
            session["couponCodes"]?.AsArray().Select(c => (string)c!).ToList());

        var priced = await promotions.QuoteAsync(cart, ct);

        Assert.True(priced.PromotionsApplied, priced.Notice);
        var expect = testCase["expect"]!;
        Assert.Equal((long)expect["discount"]!, priced.Discount);
        foreach (var (itemRef, amount) in expect["items"]?.AsObject() ?? [])
        {
            Assert.Equal((long)amount!, priced.Lines.Single(l => l.Ref == itemRef).Discount);
        }

        foreach (var (code, result) in expect["coupons"]?.AsObject() ?? [])
        {
            var answer = priced.Session!.Coupons.Single(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase));
            var actual = answer.Status == CouponStatus.Accepted ? "accepted" : "rejected:" + JsonNamingPolicy.CamelCase.ConvertName(answer.Reason.ToString()!);
            Assert.Equal((string)result!, actual, ignoreCase: true);
        }
    }
}
