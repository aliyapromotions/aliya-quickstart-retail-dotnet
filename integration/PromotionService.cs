using System.Net;
using InnovateSoftware.Promotions.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aliya.Integration;

/// <summary>
/// The whole integration in four calls, as the integration guide's "Step by step" describes it:
/// <list type="number">
/// <item><see cref="QuoteAsync"/> prices a cart without saving anything (a dry run), every time it changes.</item>
/// <item><see cref="PlaceOrderAsync"/> saves the order as a session, checks the price the customer saw, reserves,
/// takes the payment through your callback, then confirms.</item>
/// <item><see cref="ReturnAsync"/> gives back what returned lines used (budgets, codes, points).</item>
/// <item><see cref="CancelAsync"/> undoes an order.</item>
/// </list>
/// Promotions never stop a sale: when Aliya can't be reached the cart is priced normally.
/// </summary>
public sealed class PromotionService(PromotionsClient? client, IOptions<AliyaSettings> options, ILogger<PromotionService> logger)
{
    private AliyaSettings Settings => options.Value;

    // Null without a key. The methods here and their callers check Settings.Configured first; this is for one that forgets.
    private PromotionsClient Client => client ?? throw new InvalidOperationException("No API key: set ALIYA_API_KEY.");

    /// <summary>The application's currency and name; also a check that the key works.</summary>
    public Task<ApplicationInfo> GetApplicationAsync(CancellationToken cancellationToken = default) =>
        Client.GetApplicationAsync(cancellationToken);

    /// <summary>Prices a cart for showing it. Nothing is saved, reserved or counted.</summary>
    public async Task<PricedCart> QuoteAsync(CheckoutCart cart, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cart);
        if (!Settings.Configured)
        {
            return PricedCart.WithoutPromotions(cart, "Promotions are switched off: set ALIYA_API_KEY.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Settings.QuoteTimeout);
        try
        {
            var session = await Client.PutSessionAsync(
                "quote-" + Guid.NewGuid().ToString("N"),
                SessionMapper.ToSessionRequest(cart),
                new PutSessionOptions { DryRun = true },
                timeout.Token);
            return PricedCart.From(cart, session);
        }
        catch (Exception e) when (IsUnavailable(e, cancellationToken))
        {
            logger.LogWarning(e, "Pricing the cart failed; showing normal prices");
            return PricedCart.WithoutPromotions(cart, "Promotions are not available right now, so the cart shows normal prices.");
        }
    }

    /// <summary>
    /// Places an order. <paramref name="expectedTotal"/> is the total the customer saw: if the price changed in the
    /// meantime (a code ran out, a campaign ended) nothing is paid and the new price comes back to show.
    /// <paramref name="takePayment"/> charges the amount and answers whether it succeeded.
    /// </summary>
    public async Task<OrderOutcome> PlaceOrderAsync(
        string orderId,
        CheckoutCart cart,
        long expectedTotal,
        Func<long, CancellationToken, Task<bool>> takePayment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(takePayment);
        if (!Settings.Configured)
        {
            return await PayWithoutPromotionsAsync(cart, expectedTotal, takePayment, "Promotions are switched off.", cancellationToken);
        }

        // 1. Save the final order as a session under your own order id.
        Session session;
        try
        {
            session = await Client.PutSessionAsync(orderId, SessionMapper.ToSessionRequest(cart), cancellationToken: cancellationToken);
        }
        catch (Exception e) when (IsUnavailable(e, cancellationToken))
        {
            logger.LogWarning(e, "Saving order {OrderId} failed; selling without promotions", orderId);
            await TryCancelAsync(orderId, cancellationToken); // it may have been saved before the answer was lost
            return await PayWithoutPromotionsAsync(cart, expectedTotal, takePayment, "Promotions are not available right now.", cancellationToken);
        }

        // 2. The price the customer saw must still be the price.
        var priced = PricedCart.From(cart, session);
        if (priced.Total != expectedTotal)
        {
            await TryCancelAsync(orderId, cancellationToken);
            return new OrderOutcome(OrderStatus.PriceChanged, priced);
        }

        // 3. Reserve right before payment: codes, budgets and limits are held for this order.
        try
        {
            session = await Client.ReserveAsync(orderId, new LifecycleOptions { IfMatch = session.Version, ChargedDiscount = session.Totals.Discount }, cancellationToken);
        }
        catch (EffectsChangedException e)
        {
            await TryCancelAsync(orderId, cancellationToken);
            return new OrderOutcome(OrderStatus.PriceChanged, e.Session is null ? priced : PricedCart.From(cart, e.Session));
        }

        // 4. Payment. A failure releases the reservation at once.
        if (!await takePayment(session.Totals.Total, cancellationToken))
        {
            await TryCancelAsync(orderId, cancellationToken);
            return new OrderOutcome(OrderStatus.PaymentFailed, priced);
        }

        // 5. Confirm: the discount is now spent. The idempotency key comes from the order, so a retry later is safe.
        try
        {
            session = await Client.ConfirmAsync(orderId, new LifecycleOptions { IdempotencyKey = "confirm-" + orderId, ChargedDiscount = session.Totals.Discount }, cancellationToken);
        }
        catch (Exception e) when (IsUnavailable(e, cancellationToken))
        {
            // The customer has paid: keep the order. Queue the confirm and retry it with the same key within the
            // application's hold time; this quickstart only logs it.
            logger.LogError(e, "Confirming order {OrderId} failed after payment; retry ConfirmAsync with the key confirm-{OrderId}", orderId, orderId);
        }

        return new OrderOutcome(OrderStatus.Placed, PricedCart.From(cart, session));
    }

    /// <summary>Returns lines of a confirmed order by their refs.</summary>
    public Task<Session> ReturnAsync(string orderId, IEnumerable<string> lineRefs, CancellationToken cancellationToken = default) =>
        Client.ReturnItemsAsync(orderId, lineRefs, cancellationToken: cancellationToken);

    /// <summary>Cancels an order, reserved or confirmed: everything it used comes back.</summary>
    public Task<Session> CancelAsync(string orderId, CancellationToken cancellationToken = default) =>
        Client.CancelAsync(orderId, cancellationToken: cancellationToken);

    /// <summary>Saves what campaigns need to know about a customer (here the member tier).</summary>
    public async Task SaveCustomerAsync(string customerId, string? memberTier, CancellationToken cancellationToken = default)
    {
        if (Settings.Configured)
        {
            await Client.PutProfileAsync(customerId, SessionMapper.ProfileAttributes(memberTier), cancellationToken);
        }
    }

    private static async Task<OrderOutcome> PayWithoutPromotionsAsync(
        CheckoutCart cart, long expectedTotal, Func<long, CancellationToken, Task<bool>> takePayment, string notice, CancellationToken cancellationToken)
    {
        var priced = PricedCart.WithoutPromotions(cart, notice);
        if (priced.Total != expectedTotal)
        {
            return new OrderOutcome(OrderStatus.PriceChanged, priced);
        }

        return await takePayment(priced.Total, cancellationToken)
            ? new OrderOutcome(OrderStatus.Placed, priced)
            : new OrderOutcome(OrderStatus.PaymentFailed, priced);
    }

    private async Task TryCancelAsync(string orderId, CancellationToken cancellationToken)
    {
        try
        {
            await Client.CancelAsync(orderId, cancellationToken: cancellationToken);
        }
        catch (PromotionsApiException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            // Never saved: nothing to release.
        }
        catch (Exception e) when (IsUnavailable(e, cancellationToken))
        {
            logger.LogWarning(e, "Cancelling order {OrderId} failed; an unconfirmed reservation expires by itself", orderId);
        }
    }

    /// <summary>Errors that mean "Aliya can't answer now", as opposed to a bug in the request.</summary>
    private static bool IsUnavailable(Exception e, CancellationToken cancellationToken) =>
        e is HttpRequestException
        || e is TaskCanceledException or OperationCanceledException && !cancellationToken.IsCancellationRequested
        || e is PromotionsApiException { StatusCode: >= HttpStatusCode.InternalServerError or HttpStatusCode.TooManyRequests };
}

public enum OrderStatus
{
    /// <summary>Paid; the discounts are spent.</summary>
    Placed,

    /// <summary>The price is not the one the customer saw: show <see cref="OrderOutcome.Cart"/> and let them accept it.</summary>
    PriceChanged,

    /// <summary>The payment failed; nothing is held.</summary>
    PaymentFailed,
}

public sealed record OrderOutcome(OrderStatus Status, PricedCart Cart);
