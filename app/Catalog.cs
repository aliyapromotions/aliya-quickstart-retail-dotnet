using System.Text.Json;

namespace Shop;

/// <summary>
/// The shop's own products, from <c>data/products.json</c>: the same SKUs, prices and attributes as the retail
/// sample's catalogue in a new sandbox, so its campaigns apply. Replace it with your own product data.
/// </summary>
public sealed class Catalog
{
    private readonly Dictionary<string, Product> bySku;

    public Catalog(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        using var file = File.OpenRead(Path.Combine(environment.ContentRootPath, "data", "products.json"));
        var data = JsonSerializer.Deserialize<CatalogFile>(file, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("data/products.json is empty.");
        Shipping = data.Shipping;
        Products = data.Products;
        bySku = data.Products.ToDictionary(p => p.Sku, StringComparer.Ordinal);
    }

    public Product Shipping { get; }

    /// <summary>Every product, the hidden ones (only given away by a campaign) too.</summary>
    public IReadOnlyList<Product> Products { get; }

    public Product? Find(string sku) => bySku.GetValueOrDefault(sku);

    private sealed record CatalogFile(Product Shipping, List<Product> Products);
}

/// <param name="Price">In minor units (cents).</param>
/// <param name="Hidden">Not for sale on its own: a campaign gives it away (the tote bag).</param>
public sealed record Product(string Sku, string Name, long Price, string Category, string? Brand = null, bool OnSale = false, bool Hidden = false);
