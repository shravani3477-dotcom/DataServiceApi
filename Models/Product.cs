using System.ComponentModel.DataAnnotations;

namespace DataServiceApi.Models;

public class Product
{
    public int Id { get; set; }

    [Required, StringLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(50)]
    public string Category { get; set; } = string.Empty;

    [Range(0, 1_000_000)]
    public decimal Price { get; set; }

    [Range(0, int.MaxValue)]
    public int Stock { get; set; }
}

public record CategorySummary(string Category, int ProductCount, decimal AveragePrice, int TotalStock);

public record CatalogResult(IReadOnlyList<Product> Products, IReadOnlyList<CategorySummary> Summary);
