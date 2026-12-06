using System.Net;
using Aliya.Integration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Shop.Tests;

/// <summary>The integration's behaviour around the calls, against a fake Aliya (no key or network needed).</summary>
public sealed class PromotionServiceTests
{
    private static readonly CheckoutCart Cart = new("EUR", "web", [new CheckoutLine("line-1", "BOOT-CHELSEA-41", 1, 14000, "shoes")]);

    [Fact]
    public async Task A_quote_is_a_dry_run_and_shows_the_discount()
    {
        var fake = new FakeAliya(_ => FakeAliya.Json(HttpStatusCode.OK, FakeAliya.Session("quote", 14000, 2800)));

        var priced = await fake.Service().QuoteAsync(Cart, TestContext.Current.CancellationToken);

        Assert.True(priced.PromotionsApplied);
        Assert.Equal(11200, priced.Total);
        Assert.Equal(new DiscountLine("Shoe sale 20%", 2800), Assert.Single(priced.Discounts));
        Assert.Equal(["Shoe sale 20%"], priced.Lines[0].Labels);
        Assert.Contains("dryRun=true", Assert.Single(fake.Calls), StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_Aliya_is_down_the_cart_has_normal_prices()
    {
        var fake = new FakeAliya(_ => FakeAliya.Json(HttpStatusCode.ServiceUnavailable, "{}"));

        var priced = await fake.Service().QuoteAsync(Cart with { Codes = ["WELCOME10"] }, TestContext.Current.CancellationToken);

        Assert.False(priced.PromotionsApplied);
        Assert.Equal(14000, priced.Total);
        Assert.NotNull(priced.Notice);
        Assert.False(Assert.Single(priced.Codes).Accepted);
    }

    [Fact]
    public async Task A_slow_answer_gives_normal_prices_after_the_quote_timeout()
    {
        var fake = new FakeAliya(_ =>
        {
            Thread.Sleep(500);
            return FakeAliya.Json(HttpStatusCode.OK, FakeAliya.Session("quote", 14000, 2800));
        });

        var priced = await fake.Service(TimeSpan.FromMilliseconds(100)).QuoteAsync(Cart, TestContext.Current.CancellationToken);

        Assert.False(priced.PromotionsApplied);
        Assert.Equal(14000, priced.Total);
    }

    [Fact]
    public async Task An_order_is_saved_reserved_paid_and_confirmed()
    {
        var fake = new FakeAliya(request => FakeAliya.Json(HttpStatusCode.OK, FakeAliya.Session("QS-1", 14000, 2800)));
        long? paid = null;

        var outcome = await fake.Service().PlaceOrderAsync("QS-1", Cart, 11200, (amount, _) => { paid = amount; return Task.FromResult(true); }, TestContext.Current.CancellationToken);

        Assert.Equal(OrderStatus.Placed, outcome.Status);
        Assert.Equal(11200, paid);
        Assert.Equal(["PUT /v1/sessions/QS-1", "POST /v1/sessions/QS-1/reserve", "POST /v1/sessions/QS-1/confirm"], fake.Calls);
    }

    [Fact]
    public async Task A_changed_price_stops_the_order_before_payment()
    {
        var fake = new FakeAliya(request => FakeAliya.Json(HttpStatusCode.OK, FakeAliya.Session("QS-2", 14000, 0)));
        var paid = false;

        var outcome = await fake.Service().PlaceOrderAsync("QS-2", Cart, 11200, (_, _) => { paid = true; return Task.FromResult(true); }, TestContext.Current.CancellationToken);

        Assert.Equal(OrderStatus.PriceChanged, outcome.Status);
        Assert.Equal(14000, outcome.Cart.Total);
        Assert.False(paid);
        Assert.Equal(["PUT /v1/sessions/QS-2", "POST /v1/sessions/QS-2/cancel"], fake.Calls);
    }

    [Fact]
    public async Task A_failed_payment_releases_the_reservation()
    {
        var fake = new FakeAliya(request => FakeAliya.Json(HttpStatusCode.OK, FakeAliya.Session("QS-3", 14000, 2800)));

        var outcome = await fake.Service().PlaceOrderAsync("QS-3", Cart, 11200, (_, _) => Task.FromResult(false), TestContext.Current.CancellationToken);

        Assert.Equal(OrderStatus.PaymentFailed, outcome.Status);
        Assert.Equal(["PUT /v1/sessions/QS-3", "POST /v1/sessions/QS-3/reserve", "POST /v1/sessions/QS-3/cancel"], fake.Calls);
    }

    [Fact]
    public async Task When_Aliya_is_down_at_checkout_the_order_is_sold_at_normal_prices_if_that_is_what_the_customer_saw()
    {
        var fake = new FakeAliya(_ => FakeAliya.Json(HttpStatusCode.BadGateway, "{}"));

        var outcome = await fake.Service().PlaceOrderAsync("QS-4", Cart, 14000, (_, _) => Task.FromResult(true), TestContext.Current.CancellationToken);

        Assert.Equal(OrderStatus.Placed, outcome.Status);
        Assert.False(outcome.Cart.PromotionsApplied);
    }

    [Fact]
    public async Task Without_a_key_the_site_runs_with_normal_prices()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Aliya:ApiKey"] = "" }).Build();
        var services = new ServiceCollection().AddLogging();
        services.AddAliyaPromotions(configuration);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var priced = await scope.ServiceProvider.GetRequiredService<PromotionService>().QuoteAsync(Cart, TestContext.Current.CancellationToken);

        Assert.False(priced.PromotionsApplied);
        Assert.Equal(14000, priced.Total);
    }
}
