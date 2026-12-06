namespace Aliya.Integration;

/// <summary>
/// Your cart or order as the integration needs it. Map your own cart to this in one place, and keep the attribute
/// names in <see cref="SessionMapper"/>, which agrees them with the application's attributes in the admin.
/// </summary>
/// <param name="Currency">The application's currency (read it with <c>GetApplicationAsync</c>).</param>
/// <param name="Channel">Where the order is placed: <c>web</c>, <c>app</c> or <c>store</c>.</param>
/// <param name="Lines">Every line that can get a discount, shipping too: it is a line with the category <c>shipping</c>.</param>
/// <param name="CustomerId">Your id of the signed-in customer; null for a guest.</param>
/// <param name="Codes">The codes the customer entered.</param>
public sealed record CheckoutCart(
    string Currency,
    string Channel,
    IReadOnlyList<CheckoutLine> Lines,
    string? CustomerId = null,
    IReadOnlyList<string>? Codes = null);

/// <param name="Ref">Stable and unique in the cart, so a return can name the line.</param>
/// <param name="UnitPrice">The price before discounts, in minor units (cents).</param>
public sealed record CheckoutLine(
    string Ref,
    string Sku,
    int Quantity,
    long UnitPrice,
    string Category,
    string? Brand = null,
    bool OnSale = false);
