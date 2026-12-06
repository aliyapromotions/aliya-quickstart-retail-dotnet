using InnovateSoftware.Promotions.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Aliya.Integration;

public static class ServiceCollectionExtensions
{
    /// <summary>The name of the HttpClient the SDK uses.</summary>
    public const string HttpClientName = "aliya";

    /// <summary>
    /// Registers the SDK's client, <see cref="PromotionService"/> and <see cref="WebhookInbox"/>. Returns the
    /// HttpClient builder, so you can add your own handlers (logging, a proxy).
    /// </summary>
    public static IHttpClientBuilder AddAliyaPromotions(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddOptions<AliyaSettings>()
            .Bind(configuration.GetSection(AliyaSettings.Section))
            .Configure(settings =>
            {
                if (configuration["ALIYA_API_KEY"] is { Length: > 0 } key)
                {
                    settings.ApiKey = key;
                }

                if (configuration["ALIYA_API_URL"] is { Length: > 0 } url)
                {
                    settings.ApiUrl = new Uri(url);
                }

                if (configuration["ALIYA_WEBHOOK_SECRET"] is { Length: > 0 } secret)
                {
                    settings.WebhookSecret = secret;
                }
            });

        // The SDK's client needs a key, so without one (or switched off) there is none: PromotionService then gives
        // normal prices and never calls Aliya, and the site still runs.
        services.AddScoped(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AliyaSettings>>();
            var settings = options.Value;
            var client = settings.Configured
                ? new PromotionsClient(
                    provider.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName),
                    new PromotionsClientOptions { BaseAddress = settings.ApiUrl, ApiKey = settings.ApiKey })
                : null;
            return new PromotionService(client, options, provider.GetRequiredService<ILogger<PromotionService>>());
        });
        services.AddSingleton<WebhookInbox>();

        // Lifecycle calls (reserve, confirm, cancel) may take longer than a quote; quotes have their own, shorter limit.
        return services.AddHttpClient(HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(10));
    }
}
