# integration/

Everything that talks to Aliya Promotions & Loyalty, with no shop code. To use it in your own application:

1. Copy this folder into your solution and reference `Aliya.Integration.csproj` from the project that creates orders
   (it needs the `InnovateSoftware.Promotions.Client` package from nuget.org).
2. Register it: `builder.Services.AddAliyaPromotions(builder.Configuration);` and set `ALIYA_API_KEY`.
3. Map your cart to `CheckoutCart` (one line per thing that can be discounted and returned; shipping is a line too).
4. Check `SessionMapper` against your application's attributes in the admin.
5. Call `PromotionService`:

```csharp
var priced = await promotions.QuoteAsync(cart);                    // show the cart: totals, discounts, messages, codes
var outcome = await promotions.PlaceOrderAsync(orderId, cart, shownTotal, payment.ChargeAsync);
await promotions.ReturnAsync(orderId, ["line-2"]);                 // a line came back
```

| File | What it does |
|---|---|
| `ServiceCollectionExtensions.cs` | Settings (`Aliya:*` or `ALIYA_*`), the SDK client, the services |
| `AliyaSettings.cs` | Address, key, webhook secret, quote timeout, the off switch |
| `CheckoutCart.cs` | The cart the integration prices |
| `SessionMapper.cs` | Cart → session request; the attribute names |
| `PromotionService.cs` | Quote, place order (save, check, reserve, pay, confirm), return, cancel, customers |
| `PricedCart.cs` | The answer, ready to show; normal prices when Aliya can't be reached |
| `WebhookInbox.cs` | `POST /webhooks`: signature check, repeats skipped |
