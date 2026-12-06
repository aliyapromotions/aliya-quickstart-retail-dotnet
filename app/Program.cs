using System.Globalization;
using Aliya.Integration;
using Shop;

var builder = WebApplication.CreateBuilder(args);

// The integration: settings from Aliya:* or ALIYA_*, the SDK's client and PromotionService.
var aliya = builder.Services.AddAliyaPromotions(builder.Configuration);

// The call panel: records each call for the browser that caused it (never the API key).
if (builder.Configuration.GetValue("Shop:ShowCalls", true))
{
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddTransient<CallRecorder>();
    aliya.AddHttpMessageHandler<CallRecorder>();
}

builder.Services.AddSingleton<Catalog>();
builder.Services.AddSingleton<Browsers>();
builder.Services.AddSingleton<ShopInfo>();
builder.Services.AddScoped<Carts>();

var app = builder.Build();
app.UseDefaultFiles();

// The page is plain files: browsers check for a newer copy on every load, so a change shows up at once.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = file => file.Context.Response.Headers.CacheControl = "no-cache" });

// Every API call of the page belongs to one browser (a cookie), so the call panel shows only its own calls.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.RequestServices.GetRequiredService<Browsers>().For(context);
    }

    await next(context);
});

var customers = new (string Key, string Label, string? Tier)[]
{
    ("guest", "Guest", null),
    ("new", "New customer", "standard"),
    ("silver", "Silver member", "silver"),
    ("gold", "Gold member", "gold"),
};

var api = app.MapGroup("/api");

api.MapGet("/shop", async (Catalog catalog, ShopInfo shop, CancellationToken ct) =>
{
    var application = await shop.GetAsync(ct);
    return Results.Ok(new
    {
        application,
        showCalls = app.Configuration.GetValue("Shop:ShowCalls", true),
        customers = customers.Select(c => new { c.Key, c.Label }),
        products = catalog.Products.Where(p => !p.Hidden),
    });
});

api.MapGet("/cart", async (HttpContext context, Browsers browsers, Carts carts, CancellationToken ct) =>
{
    var browser = browsers.For(context);
    var (_, priced) = await carts.QuoteAsync(browser, ct);
    return Results.Ok(carts.View(browser, priced));
});

api.MapPost("/cart/lines", async (AddLine body, HttpContext context, Browsers browsers, Catalog catalog, Carts carts, CancellationToken ct) =>
{
    if (catalog.Find(body.Sku) is not { Hidden: false })
    {
        return Results.BadRequest(new { error = "No such product." });
    }

    var browser = browsers.For(context);
    lock (browser.Gate)
    {
        var index = browser.Lines.FindIndex(l => l.Sku == body.Sku && !l.FreeItem);
        if (index >= 0)
        {
            browser.Lines[index] = browser.Lines[index] with { Quantity = browser.Lines[index].Quantity + 1 };
        }
        else
        {
            browser.Lines.Add(new CartLine(browser.NewLineRef(), body.Sku, 1));
        }
    }

    var (_, priced) = await carts.QuoteAsync(browser, ct);
    return Results.Ok(carts.View(browser, priced));
});

api.MapPut("/cart/lines/{lineRef}", async (string lineRef, SetQuantity body, HttpContext context, Browsers browsers, Carts carts, CancellationToken ct) =>
{
    var browser = browsers.For(context);
    lock (browser.Gate)
    {
        var index = browser.Lines.FindIndex(l => l.Ref == lineRef && !l.FreeItem);
        if (index >= 0)
        {
            if (body.Quantity <= 0)
            {
                browser.Lines.RemoveAt(index);
            }
            else
            {
                browser.Lines[index] = browser.Lines[index] with { Quantity = Math.Min(body.Quantity, 99) };
            }
        }
    }

    var (_, priced) = await carts.QuoteAsync(browser, ct);
    return Results.Ok(carts.View(browser, priced));
});

api.MapPost("/cart/codes", async (AddCode body, HttpContext context, Browsers browsers, Carts carts, CancellationToken ct) =>
{
    var code = body.Code?.Trim() ?? "";
    if (code.Length is 0 or > 64)
    {
        return Results.BadRequest(new { error = "Enter a code." });
    }

    var browser = browsers.For(context);
    lock (browser.Gate)
    {
        if (!browser.Codes.Contains(code, StringComparer.OrdinalIgnoreCase) && browser.Codes.Count < 5)
        {
            browser.Codes.Add(code);
        }
    }

    var (_, priced) = await carts.QuoteAsync(browser, ct);
    return Results.Ok(carts.View(browser, priced));
});

api.MapDelete("/cart/codes/{code}", async (string code, HttpContext context, Browsers browsers, Carts carts, CancellationToken ct) =>
{
    var browser = browsers.For(context);
    lock (browser.Gate)
    {
        browser.Codes.RemoveAll(c => string.Equals(c, code, StringComparison.OrdinalIgnoreCase));
    }

    var (_, priced) = await carts.QuoteAsync(browser, ct);
    return Results.Ok(carts.View(browser, priced));
});

// "Sign in" as an example customer. Each choice is a new customer id, so a first-order code works again.
api.MapPost("/customer", async (SetCustomer body, HttpContext context, Browsers browsers, Carts carts, PromotionService promotions, CancellationToken ct) =>
{
    var choice = customers.FirstOrDefault(c => c.Key == body.Key);
    if (choice.Key is null)
    {
        return Results.BadRequest(new { error = "No such customer." });
    }

    var browser = browsers.For(context);
    var customer = choice.Key == "guest"
        ? Customer.Guest
        : new Customer(choice.Key, choice.Label, $"qs-{browser.Id[..8]}-{choice.Key}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}", choice.Tier);
    if (customer.Id is not null)
    {
        await promotions.SaveCustomerAsync(customer.Id, customer.MemberTier, ct);
    }

    browser.Customer = customer;
    var (_, priced) = await carts.QuoteAsync(browser, ct);
    return Results.Ok(carts.View(browser, priced));
});

api.MapPost("/checkout", async (PlaceOrder body, HttpContext context, Browsers browsers, Carts carts, Catalog catalog, PromotionService promotions, CancellationToken ct) =>
{
    var browser = browsers.For(context);
    var cart = await carts.ToCheckoutCartAsync(browser, ct);
    if (cart.Lines.Count == 0)
    {
        return Results.BadRequest(new { error = "Your cart is empty." });
    }

    var orderId = "QS-" + DateTimeOffset.UtcNow.ToString("yyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();

    // Your payment provider goes here. The example "pays" at once, or fails when the page asks it to.
    Task<bool> TakePayment(long amount, CancellationToken token) => Task.FromResult(!body.FailPayment);

    var outcome = await promotions.PlaceOrderAsync(orderId, cart, body.ExpectedTotal, TakePayment, ct);
    if (outcome.Status != OrderStatus.Placed)
    {
        return Results.Ok(new
        {
            status = outcome.Status.ToString(),
            error = outcome.Status == OrderStatus.PriceChanged
                ? "The price changed while you were checking out. Please check your cart."
                : "The payment failed. Nothing was charged and your discounts are released.",
            cart = carts.View(browser, outcome.Cart),
        });
    }

    var order = new Order
    {
        Id = orderId,
        PlacedAt = DateTimeOffset.UtcNow,
        CustomerLabel = browser.Customer.Label,
        Lines = cart.Lines.Select(l =>
        {
            var priced = outcome.Cart.Lines.First(p => p.Ref == l.Ref);
            var name = l.Ref == Carts.ShippingRef ? catalog.Shipping.Name : catalog.Find(l.Sku)?.Name ?? l.Sku;
            var free = browser.Lines.Any(b => b.Ref == l.Ref && b.FreeItem);
            return new OrderLine(l.Ref, l.Sku, name, l.Quantity, priced.Subtotal, priced.Discount, priced.Total, free);
        }).ToList(),
        Subtotal = outcome.Cart.Subtotal,
        Discount = outcome.Cart.Discount,
        Total = outcome.Cart.Total,
        Discounts = [.. outcome.Cart.Discounts],
        PromotionsApplied = outcome.Cart.PromotionsApplied,
    };
    lock (browser.Gate)
    {
        browser.Orders.Insert(0, order);
        browser.Lines.Clear();
        browser.Codes.Clear();
    }

    return Results.Ok(new { status = outcome.Status.ToString(), order });
});

api.MapGet("/orders", (HttpContext context, Browsers browsers) => Results.Ok(browsers.For(context).Orders));

api.MapPost("/orders/{orderId}/returns", async (string orderId, ReturnLines body, HttpContext context, Browsers browsers, PromotionService promotions, CancellationToken ct) =>
{
    var browser = browsers.For(context);
    var order = browser.Orders.FirstOrDefault(o => o.Id == orderId);
    var refs = body.Refs?.Where(r => order?.Lines.Any(l => l.Ref == r && !l.Returned) == true).ToList() ?? [];
    if (order is null || refs.Count == 0)
    {
        return Results.BadRequest(new { error = "Choose lines of the order that aren't returned yet." });
    }

    if (order.PromotionsApplied)
    {
        await promotions.ReturnAsync(orderId, refs, ct);
    }

    foreach (var line in order.Lines.Where(l => refs.Contains(l.Ref)))
    {
        line.Returned = true; // refund line.Total, the price after its discount, through your payment provider
    }

    return Results.Ok(order);
});

api.MapGet("/calls", (int? after, HttpContext context, Browsers browsers) => Results.Ok(browsers.For(context).Calls.Since(after ?? 0)));
api.MapDelete("/calls", (HttpContext context, Browsers browsers) =>
{
    browsers.For(context).Calls.Clear();
    return Results.NoContent();
});

// Aliya's webhooks (optional): set ALIYA_WEBHOOK_SECRET and point an endpoint in the admin at <shop>/webhooks.
app.MapAliyaWebhooks("/webhooks");

app.Run();

internal sealed record AddLine(string Sku);

internal sealed record SetQuantity(int Quantity);

internal sealed record AddCode(string? Code);

internal sealed record SetCustomer(string Key);

internal sealed record PlaceOrder(long ExpectedTotal, bool FailPayment);

internal sealed record ReturnLines(List<string>? Refs);

/// <summary>For the tests' WebApplicationFactory.</summary>
public partial class Program;
