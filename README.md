# Aliya retail quickstart (.NET)

A small web shop with [Aliya Promotions & Loyalty](https://www.aliyapromotions.com) built in: products, a cart with
discounts and codes, checkout and returns. Every discount comes from your own sandbox, so you can change a campaign in
the admin and see the cart change, without touching the code.

Start from it, or copy its `integration/` folder into your own application.

## Five minutes to your first discount

1. **Get a sandbox.** [Sign up free](https://manage.aliyapromotions.com/sign-up?plan=sandbox&src=quickstart-retail&scenario=retail)
   and, on the Welcome form, keep **Retail & e-commerce**. You get a sandbox application with the sample's products,
   campaigns and codes, and its API key. Copy the key: it is shown once.
2. **Get the code.** [Use this template](https://github.com/aliyapromotions/aliya-quickstart-retail-dotnet/generate) for your own copy on
   GitHub, or [open it in Codespaces](https://codespaces.new/aliyapromotions/aliya-quickstart-retail-dotnet?quickstart=1) to run it in the
   browser. Codespaces asks for `ALIYA_API_KEY`; paste the key.
3. **Run it.** In Codespaces it starts by itself. Locally, with the [.NET 10 SDK](https://dotnet.microsoft.com/download):

   ```bash
   cp .env.example .env            # put your key in ALIYA_API_KEY, or:
   export ALIYA_API_KEY=isp_test_...
   dotnet run --project app        # http://localhost:5200
   ```

   Or with Docker: `docker compose up --build`.
4. **Shop.** Add the Chelsea boots: the **Shoe sale** discount (20%) applies. Add more than 50.00 in products: shipping becomes free.
   Choose **New customer** and enter `WELCOME10`. Open a call in **Calls to Aliya** to see what was sent and answered.
5. **Change a campaign.** In the admin, open the sandbox application's **Shoe sale 20%**, make it 30% and publish.
   Reload the cart: the boots are now 30% off. No code changed, nothing redeployed.

## What is where

```
integration/   what you copy: the SDK set-up, the cart → session mapping, quote, place order, returns, webhooks
app/           the example shop: products (data/products.json), cart, checkout, orders, the calls panel
tests/         unit tests, and the sample's test cases run against your sandbox
```

The flow follows the integration guide's [step by step](https://api.aliyapromotions.com/docs/guides/step-by-step-an-order-or-booking-system):

| Customer does | Shop calls | In `integration/` |
|---|---|---|
| Changes the cart | `PUT /v1/sessions/{temporary id}?dryRun=true`: a quote, nothing saved | `PromotionService.QuoteAsync` |
| Signs in | `PUT /v1/profiles/{id}` with the member tier | `PromotionService.SaveCustomerAsync` |
| Places the order | `PUT /v1/sessions/{order id}`, then `reserve`, payment, `confirm` | `PromotionService.PlaceOrderAsync` |
| Returns a line | `POST /v1/sessions/{order id}/returns` | `PromotionService.ReturnAsync` |

Where Aliya can't be reached, the cart shows normal prices and the sale goes on: promotions never stop a sale.

## Making it yours

- **Your cart.** `app/Carts.cs` turns the shop's cart into a `CheckoutCart`. Do the same from your own order model.
- **Your attributes.** `integration/SessionMapper.cs` is the only place that names attributes (`channel`, `category`,
  `brand`, `onSale`, `memberTier`). They must match your application's attributes in the admin
  (**Applications → Attributes**); campaigns can only use what you send.
- **Your payment.** `TakePayment` in `app/Program.cs` stands for your payment provider. Confirm only after the payment
  succeeded; if confirm fails after payment, retry it with the same idempotency key (`confirm-<order id>`).
- **Your customers.** Send your own customer id when someone is signed in; leave it out for guests.
- **Switch it off.** `Aliya__Enabled=false` turns promotions off without a release.

## Tests

```bash
dotnet test --solution RetailQuickstart.slnx
```

Without a key, the unit tests run and the sandbox cases are skipped. With `ALIYA_API_KEY` set to a sandbox made with
the retail sample, each case of `tests/test-cases.json` is priced through your `SessionMapper` (as a dry run: nothing
is saved or spent) and must get the expected discount. Run them after changing the mapping.

## Webhooks (optional)

To hear about confirmed orders, returns and points as they happen: in the admin, make a webhook endpoint pointing at
`https://<your shop>/webhooks` (a public address: in Codespaces, make port 5200 public), and set its secret as
`ALIYA_WEBHOOK_SECRET`. `integration/WebhookInbox.cs` checks each delivery's signature and skips repeats.

## With a coding agent

`AGENTS.md` tells a coding agent how this integration is built and what not to change. Aliya's MCP server lets the
agent read your application's campaigns and simulate carts while it works (you sign in and choose what it may do):
in VS Code and Codespaces it is set up already (`.vscode/mcp.json`: trust the folder, click **Start** above `aliya`,
sign in, then use Copilot in agent mode); for another agent, copy `mcp.example.json` into its MCP settings.
A prompt to start with:

> Integrate Aliya Promotions into my checkout. Use the retail quickstart's `integration/` folder as the reference: map
> my cart to `CheckoutCart`, price on the server with `QuoteAsync`, place orders with `PlaceOrderAsync` after my
> payment provider, and read the API key from the environment. Then run the sandbox test cases.

## Links

- Developer docs: https://api.aliyapromotions.com/docs/
- API reference (OpenAPI 3.1): https://api.aliyapromotions.com/openapi/v1.json
- .NET SDK: https://www.nuget.org/packages/InnovateSoftware.Promotions.Client
- The same shop in TypeScript on Node.js: https://github.com/aliyapromotions/aliya-quickstart-node
- Live demo of a larger shop: https://mall.aliyapromotions.com

## Licence

MIT for this code: use, change and ship it in your own products. Using Aliya itself is subject to its terms.
