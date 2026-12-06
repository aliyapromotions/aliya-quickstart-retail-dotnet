using System.Collections.Concurrent;

namespace Shop;

/// <summary>
/// Each browser's cart, customer, orders and calls, kept in memory and found by a cookie. A real shop keeps carts and
/// orders in its database; nothing here is needed for the integration.
/// </summary>
public sealed class Browsers
{
    private const string Cookie = "quickstart-browser";
    private readonly ConcurrentDictionary<string, Browser> browsers = new(StringComparer.Ordinal);

    public Browser For(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Items[Cookie] is Browser known)
        {
            return known;
        }

        if (context.Request.Cookies[Cookie] is not { Length: 32 } id || !browsers.ContainsKey(id))
        {
            id = Guid.NewGuid().ToString("N");
            context.Response.Cookies.Append(Cookie, id, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true });
        }

        var browser = browsers.GetOrAdd(id, key => new Browser(key));
        context.Items[Cookie] = browser;
        return browser;
    }

    /// <summary>The browser of a request that has already been seen, for the call panel.</summary>
    public static Browser? Current(HttpContext? context) => context?.Items[Cookie] as Browser;
}

public sealed class Browser(string id)
{
    private int nextLine = 1;

    public string Id { get; } = id;

    public Lock Gate { get; } = new();

    public List<CartLine> Lines { get; } = [];

    public List<string> Codes { get; } = [];

    public Customer Customer { get; set; } = Customer.Guest;

    public List<Order> Orders { get; } = [];

    public CallLog Calls { get; } = new();

    public string NewLineRef() => "line-" + nextLine++;
}

/// <param name="FreeItem">Added by the shop because a campaign gives it away.</param>
public sealed record CartLine(string Ref, string Sku, int Quantity, bool FreeItem = false);

/// <summary>Who is shopping. A real shop uses its own customer id when someone is signed in.</summary>
public sealed record Customer(string Key, string Label, string? Id, string? MemberTier)
{
    public static readonly Customer Guest = new("guest", "Guest", null, null);
}

public sealed class Order
{
    public required string Id { get; init; }

    public required DateTimeOffset PlacedAt { get; init; }

    public required string CustomerLabel { get; init; }

    public required List<OrderLine> Lines { get; init; }

    public required long Subtotal { get; init; }

    public required long Discount { get; init; }

    public required long Total { get; init; }

    public required List<Aliya.Integration.DiscountLine> Discounts { get; init; }

    public required bool PromotionsApplied { get; init; }
}

public sealed record OrderLine(string Ref, string Sku, string Name, int Quantity, long Subtotal, long Discount, long Total, bool FreeItem)
{
    public bool Returned { get; set; }
}
