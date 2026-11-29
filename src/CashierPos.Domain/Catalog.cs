using CashierPos.Domain.Common;

namespace CashierPos.Domain.Catalog;

public sealed class Category : Entity
{
    public string Name { get; set; } = "";
    public List<Translation> Translations { get; set; } = [];
    public Guid? ParentId { get; set; }
    public bool IsActive { get; set; } = true;

    public string DisplayName(string culture) => Translations.Pick(culture, Name);
}

/// <summary>
/// A sellable item. Variants (size × colour) are child products linked by <see cref="ParentProductId"/>,
/// each with its own SKU, barcode and stock.
/// </summary>
public sealed class Product : Entity
{
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public List<Translation> Translations { get; set; } = [];
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public string Unit { get; set; } = "pcs";
    public decimal Price { get; set; }
    /// <summary>Weighted average cost, updated on goods receipt.</summary>
    public decimal Cost { get; set; }
    /// <summary>Tax rate in percent, e.g. 14.</summary>
    public decimal TaxRate { get; set; }
    public bool TrackStock { get; set; } = true;
    public decimal ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;

    // Grocery
    public bool IsWeighed { get; set; }
    /// <summary>5-digit item code printed by the scale inside weighed barcodes.</summary>
    public string? ScaleCode { get; set; }
    public bool TrackExpiry { get; set; }

    // Clothing & toys
    public Guid? ParentProductId { get; set; }
    public string? Size { get; set; }
    public string? Color { get; set; }

    // Spare parts & accessories
    public string? PartNumber { get; set; }
    /// <summary>Free text such as "Toyota Corolla 2015-2020; Yaris 2018".</summary>
    public string? Compatibility { get; set; }

    // Electrical, appliances, furniture
    public bool TrackSerial { get; set; }
    public int WarrantyMonths { get; set; }

    public List<ProductBarcode> Barcodes { get; set; } = [];

    public string DisplayName(string culture) => Translations.Pick(culture, Name);
}

public sealed class ProductBarcode : Entity
{
    public Guid ProductId { get; set; }
    public string Code { get; set; } = "";
}

/// <summary>Restaurant recipe: selling one <see cref="ProductId"/> consumes <see cref="Quantity"/> of <see cref="IngredientId"/>.</summary>
public sealed class RecipeItem : Entity
{
    public Guid ProductId { get; set; }
    public Guid IngredientId { get; set; }
    public decimal Quantity { get; set; }
}
