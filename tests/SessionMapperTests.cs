using Aliya.Integration;

namespace Shop.Tests;

public sealed class SessionMapperTests
{
    [Fact]
    public void A_cart_becomes_a_session_request_with_the_attribute_names_of_the_application()
    {
        var cart = new CheckoutCart(
            "EUR",
            "web",
            [
                new CheckoutLine("line-1", "SNK-RUN-42", 2, 8000, "shoes", OnSale: true),
                new CheckoutLine("line-2", "JKT-WOOL-M", 1, 12000, "clothing", Brand: "Harbour"),
                new CheckoutLine("shipping", "SHIP-STD", 1, 495, "shipping"),
            ],
            "customer-7",
            ["WELCOME10"]);

        var request = SessionMapper.ToSessionRequest(cart);

        Assert.Equal("EUR", request.Currency);
        Assert.Equal("customer-7", request.ProfileId);
        Assert.Equal("web", request.Attributes!["channel"]);
        Assert.Equal(["WELCOME10"], request.CouponCodes!);
        Assert.Equal(3, request.Items.Count);
        Assert.Equal(2, request.Items[0].Quantity);
        Assert.Equal(8000, request.Items[0].UnitPrice);
        Assert.Equal(true, request.Items[0].Attributes!["onSale"]);
        Assert.False(request.Items[0].Attributes!.ContainsKey("brand"));
        Assert.Equal("Harbour", request.Items[1].Attributes!["brand"]);
        Assert.False(request.Items[1].Attributes!.ContainsKey("onSale"));
        Assert.Equal("shipping", request.Items[2].Attributes!["category"]);
    }

    [Fact]
    public void A_guest_without_codes_sends_no_profile_and_no_codes()
    {
        var request = SessionMapper.ToSessionRequest(new CheckoutCart("EUR", "web", [new CheckoutLine("l", "CAP-LOGO", 1, 2000, "accessories")]));

        Assert.Null(request.ProfileId);
        Assert.Null(request.CouponCodes);
    }

    [Fact]
    public void A_customer_without_a_tier_is_standard() =>
        Assert.Equal("standard", SessionMapper.ProfileAttributes(null)["memberTier"]);
}
