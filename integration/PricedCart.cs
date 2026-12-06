using InnovateSoftware.Promotions.Client;

namespace Aliya.Integration;

/// <summary>A cart with its discounts, ready to show: one discount line per label, the messages and a text per code.</summary>
/// <param name="PromotionsApplied">False when Aliya couldn't be reached (or is switched off): the cart has normal prices.</param>
/// <param name="Notice">A text for the customer when promotions are not available, otherwise null.</param>
/// <param name="FreeSkusOffered">SKUs a campaign gives free: add the ones in <paramref name="FreeItemsToAdd"/>; remove lines you added whose SKU is no longer here.</param>
/// <param name="Session">The answer itself, for what this record leaves out; null without promotions.</param>
public sealed record PricedCart(
    bool PromotionsApplied,
    long Subtotal,
    long Discount,
    long Total,
    IReadOnlyList<PricedLine> Lines,
    IReadOnlyList<DiscountLine> Discounts,
    IReadOnlyList<CartMessage> Messages,
    IReadOnlyList<CodeResult> Codes,
    IReadOnlyList<FreeItem> FreeItemsToAdd,
    IReadOnlyList<string> FreeSkusOffered,
    string? Notice,
    Session? Session)
{
    /// <summary>Reads an answer from Aliya.</summary>
    public static PricedCart From(CheckoutCart cart, Session session)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(session);
        var lines = cart.Lines.Select(line =>
        {
            var totals = session.Items.FirstOrDefault(i => i.Ref == line.Ref);
            var subtotal = totals?.Subtotal ?? line.UnitPrice * line.Quantity;
            var labels = session.Effects
                .Where(e => e.ItemRef == line.Ref && e.Amount > 0 && e.Label is not null)
                .Select(e => e.Label!)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return new PricedLine(line.Ref, subtotal, totals?.Discount ?? 0, totals?.Total ?? subtotal, labels);
        }).ToList();

        return new PricedCart(
            true,
            session.Totals.Subtotal,
            session.Totals.Discount,
            session.Totals.Total,
            lines,
            session.Effects
                .Where(e => e.Amount > 0)
                .GroupBy(e => e.Label ?? "Discount", StringComparer.Ordinal)
                .Select(g => new DiscountLine(g.Key, g.Sum(e => e.Amount)))
                .ToList(),
            session.Messages.Select(m => new CartMessage(m.Text, m.Kind == MessageKind.NearMiss)).ToList(),
            session.Coupons.Select(c => new CodeResult(c.Code, c.Status == CouponStatus.Accepted, c.Status == CouponStatus.Accepted ? null : RefusalText(c.Reason))).ToList(),
            session.Effects
                .Where(e => e.IsFreeItemToAdd && e.Sku is not null)
                .Select(e => new FreeItem(e.Sku!, e.Quantity ?? 1))
                .ToList(),
            session.Effects
                .Where(e => e.Type == EffectType.AddFreeItem && e.Sku is not null)
                .Select(e => e.Sku!)
                .Distinct(StringComparer.Ordinal)
                .ToList(),
            null,
            session);
    }

    /// <summary>The cart at normal prices, for when Aliya can't be reached: promotions must never stop a sale.</summary>
    public static PricedCart WithoutPromotions(CheckoutCart cart, string? notice)
    {
        ArgumentNullException.ThrowIfNull(cart);
        var lines = cart.Lines.Select(l => new PricedLine(l.Ref, l.UnitPrice * l.Quantity, 0, l.UnitPrice * l.Quantity, [])).ToList();
        var subtotal = lines.Sum(l => l.Subtotal);
        var codes = (cart.Codes ?? []).Select(c => new CodeResult(c, false, "Your code can't be checked right now.")).ToList();
        return new PricedCart(false, subtotal, 0, subtotal, lines, [], [], codes, [], [], notice, null);
    }

    /// <summary>A text for the customer per refusal reason.</summary>
    public static string RefusalText(CouponRejection? reason) => reason switch
    {
        CouponRejection.NotFound => "This code doesn't exist or doesn't work for this cart.",
        CouponRejection.NotStarted => "This code can't be used yet.",
        CouponRejection.Expired => "This code has expired.",
        CouponRejection.UsageLimitReached => "This code has been used up.",
        CouponRejection.ProfileLimitReached => "You have already used this offer.",
        CouponRejection.ProfileRequired => "Sign in to use this code.",
        CouponRejection.WrongRecipient => "This code belongs to another customer.",
        CouponRejection.CampaignNotActive => "This offer has ended.",
        CouponRejection.ConditionsNotMet => "Your order doesn't meet this code's conditions.",
        CouponRejection.NotCombinable => "This code can't be combined with your other discounts.",
        CouponRejection.DiscountLimitReached => "Your order already has the biggest discount it can get.",
        _ => "This code can't be used.",
    };
}

/// <param name="Labels">The discounts on this line, e.g. "Shoe sale 20%".</param>
public sealed record PricedLine(string Ref, long Subtotal, long Discount, long Total, IReadOnlyList<string> Labels);

public sealed record DiscountLine(string Label, long Amount);

/// <param name="NearMiss">True for "spend 12.50 more for free shipping" messages.</param>
public sealed record CartMessage(string Text, bool NearMiss);

public sealed record CodeResult(string Code, bool Accepted, string? Message);

public sealed record FreeItem(string Sku, int Quantity);
