using InnovateSoftware.Promotions.Client;

namespace Aliya.Integration;

/// <summary>
/// The one place that turns a cart into a session request. Campaigns can only use what is sent here, so these
/// attribute names are the ones of the application in the admin (Applications → Attributes):
/// session <c>channel</c>; item <c>category</c>, <c>brand</c> and <c>onSale</c>; profile <c>memberTier</c>.
/// </summary>
public static class SessionMapper
{
    public static SessionRequest ToSessionRequest(CheckoutCart cart)
    {
        ArgumentNullException.ThrowIfNull(cart);
        return new SessionRequest
        {
            Currency = cart.Currency,
            ProfileId = cart.CustomerId,
            Attributes = new Dictionary<string, object?> { ["channel"] = cart.Channel },
            Items = cart.Lines.Select(ToItem).ToList(),
            CouponCodes = cart.Codes is { Count: > 0 } codes ? [.. codes] : null,
        };
    }

    public static SessionItem ToItem(CheckoutLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var attributes = new Dictionary<string, object?> { ["category"] = line.Category };
        if (line.Brand is not null)
        {
            attributes["brand"] = line.Brand;
        }

        if (line.OnSale)
        {
            attributes["onSale"] = true;
        }

        return new SessionItem { Ref = line.Ref, Sku = line.Sku, Quantity = line.Quantity, UnitPrice = line.UnitPrice, Attributes = attributes };
    }

    /// <summary>The customer's attributes that campaigns use (member prices by tier).</summary>
    public static Dictionary<string, object?> ProfileAttributes(string? memberTier) =>
        new() { ["memberTier"] = memberTier ?? "standard" };
}
