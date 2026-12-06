namespace Aliya.Integration;

/// <summary>
/// Settings, from the configuration section <c>Aliya</c> (<c>Aliya__ApiKey</c> as an environment variable) or the
/// flat names <c>ALIYA_API_KEY</c>, <c>ALIYA_API_URL</c> and <c>ALIYA_WEBHOOK_SECRET</c>.
/// </summary>
public sealed class AliyaSettings
{
    public const string Section = "Aliya";

    /// <summary>The Integration API. Aliya's hosted service unless you were given another address.</summary>
    public Uri ApiUrl { get; set; } = new("https://api.aliyapromotions.com");

    /// <summary>The application's API key (<c>isp_test_…</c> for a sandbox). Keep it on the server, never in the browser or the repository.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>The webhook endpoint's secret, if you made one in the admin. Without it <c>/webhooks</c> answers 404.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>
    /// Off switches promotions off without a release: carts get normal prices and no calls are made
    /// (the go-live checklist asks for such a switch).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How long a price quote may take before the cart shows normal prices (the integration guide's 1.5 seconds).</summary>
    public TimeSpan QuoteTimeout { get; set; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Whether there is a key, so calls can be made at all.</summary>
    public bool Configured => Enabled && !string.IsNullOrWhiteSpace(ApiKey);
}
