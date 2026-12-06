using Aliya.Integration;
using InnovateSoftware.Promotions.Client;
using Microsoft.Extensions.Options;

namespace Shop;

/// <summary>
/// The application's name and currency, read once from Aliya with the key. A new sandbox's currency is the
/// platform's (EUR or USD), so the shop takes it from there instead of assuming one.
/// </summary>
public sealed class ShopInfo(IServiceScopeFactory scopes, IOptions<AliyaSettings> options, ILogger<ShopInfo> logger)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private ApplicationSummary? known;

    public async Task<ApplicationSummary> GetAsync(CancellationToken cancellationToken)
    {
        if (known is not null)
        {
            return known;
        }

        if (!options.Value.Configured)
        {
            return new ApplicationSummary(null, "EUR", null, "Set ALIYA_API_KEY to the key of your sandbox application.");
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (known is null)
            {
                using var scope = scopes.CreateScope();
                var application = await scope.ServiceProvider.GetRequiredService<PromotionService>().GetApplicationAsync(cancellationToken);
                known = new ApplicationSummary(application.Name, application.Currency, application.Environment.ToString().ToLowerInvariant(), null);
            }

            return known;
        }
        catch (Exception e) when (e is PromotionsApiException or HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(e, "Reading the application failed");
            var problem = e is PromotionsApiException { StatusCode: System.Net.HttpStatusCode.Unauthorized }
                ? "The API key was refused: check ALIYA_API_KEY."
                : "Aliya can't be reached at " + options.Value.ApiUrl + ".";
            return new ApplicationSummary(null, "EUR", null, problem);
        }
        finally
        {
            gate.Release();
        }
    }
}

/// <param name="Problem">Why promotions don't work, for the banner; null when the key works.</param>
public sealed record ApplicationSummary(string? Name, string Currency, string? Environment, string? Problem);
