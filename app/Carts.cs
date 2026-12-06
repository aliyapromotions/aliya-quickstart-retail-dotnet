using Aliya.Integration;

namespace Shop;

/// <summary>
/// The shop's side of the integration: turns a browser's cart into a <see cref="CheckoutCart"/> (the mapping), asks
/// <see cref="PromotionService"/> for the price, and adds or removes free items a campaign offers.
/// </summary>
public sealed class Carts(Catalog catalog, PromotionService promotions, ShopInfo shop)
{
    public const string ShippingRef = "shipping";

    /// <summary>Your cart → the integration's cart. Shipping is a line of its own, so free-shipping campaigns can discount it.</summary>
    public async Task<CheckoutCart> ToCheckoutCartAsync(Browser browser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var currency = (await shop.GetAsync(cancellationToken)).Currency;
        lock (browser.Gate)
        {
            var lines = browser.Lines
                .Select(l => (Line: l, Product: catalog.Find(l.Sku)))
                .Where(x => x.Product is not null)
                .Select(x => new CheckoutLine(x.Line.Ref, x.Product!.Sku, x.Line.Quantity, x.Product.Price, x.Product.Category, x.Product.Brand, x.Product.OnSale))
                .ToList();
            if (lines.Count > 0)
            {
                var shipping = catalog.Shipping;
                lines.Add(new CheckoutLine(ShippingRef, shipping.Sku, 1, shipping.Price, shipping.Category));
            }

            return new CheckoutCart(currency, "web", lines, browser.Customer.Id, [.. browser.Codes]);
        }
    }

    /// <summary>Prices the cart. A campaign's free item is added at its normal price and the next quote makes it free.</summary>
    public async Task<(CheckoutCart Cart, PricedCart Priced)> QuoteAsync(Browser browser, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(browser);
        var cart = await ToCheckoutCartAsync(browser, cancellationToken);
        if (cart.Lines.Count == 0)
        {
            return (cart, PricedCart.WithoutPromotions(cart, null)); // nothing to price, no call
        }

        var priced = await promotions.QuoteAsync(cart, cancellationToken);
        for (var round = 0; round < 3 && priced.PromotionsApplied && FreeItemsChanged(browser, priced); round++)
        {
            cart = await ToCheckoutCartAsync(browser, cancellationToken);
            priced = await promotions.QuoteAsync(cart, cancellationToken);
        }

        return (cart, priced);
    }

    private bool FreeItemsChanged(Browser browser, PricedCart priced)
    {
        lock (browser.Gate)
        {
            var changed = false;
            foreach (var free in priced.FreeItemsToAdd)
            {
                if (catalog.Find(free.Sku) is not null && !browser.Lines.Any(l => l.FreeItem && l.Sku == free.Sku))
                {
                    browser.Lines.Add(new CartLine(browser.NewLineRef(), free.Sku, free.Quantity, FreeItem: true));
                    changed = true;
                }
            }

            changed |= browser.Lines.RemoveAll(l => l.FreeItem && !priced.FreeSkusOffered.Contains(l.Sku)) > 0;
            return changed;
        }
    }

    /// <summary>What the page shows of the cart.</summary>
    public CartView View(Browser browser, PricedCart priced)
    {
        ArgumentNullException.ThrowIfNull(browser);
        ArgumentNullException.ThrowIfNull(priced);
        lock (browser.Gate)
        {
            var lines = browser.Lines
                .Select(l => (Line: l, Product: catalog.Find(l.Sku)!, Priced: priced.Lines.FirstOrDefault(p => p.Ref == l.Ref)))
                .Where(x => x.Product is not null && x.Priced is not null)
                .Select(x => new CartLineView(x.Line.Ref, x.Product.Sku, x.Product.Name, x.Line.Quantity, x.Product.Price, x.Priced!.Subtotal, x.Priced.Discount, x.Priced.Total, x.Priced.Labels, x.Line.FreeItem))
                .ToList();
            var shipping = priced.Lines.FirstOrDefault(p => p.Ref == ShippingRef);
            return new CartView(
                lines,
                shipping is null ? null : new AmountView(shipping.Subtotal, shipping.Discount, shipping.Total),
                new AmountView(priced.Subtotal, priced.Discount, priced.Total),
                priced.Discounts,
                priced.Messages,
                priced.Codes,
                priced.Notice,
                browser.Customer.Key);
        }
    }
}

public sealed record CartView(
    List<CartLineView> Lines,
    AmountView? Shipping,
    AmountView Totals,
    IReadOnlyList<DiscountLine> Discounts,
    IReadOnlyList<CartMessage> Messages,
    IReadOnlyList<CodeResult> Codes,
    string? Notice,
    string Customer);

public sealed record CartLineView(string Ref, string Sku, string Name, int Quantity, long UnitPrice, long Subtotal, long Discount, long Total, IReadOnlyList<string> Labels, bool FreeItem);

public sealed record AmountView(long Subtotal, long Discount, long Total);
