using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;

namespace CashierPos.Domain.Settings;

/// <summary>One row per store. The business profile decides which features are switched on.</summary>
public sealed class StoreSettings : Entity
{
    public string StoreName { get; set; } = "My Store";
    public BusinessProfile Profile { get; set; } = BusinessProfile.Retail;
    public List<string> EnabledFeatures { get; set; } = [];
    public string Currency { get; set; } = "EGP";
    public string DefaultCulture { get; set; } = "ar";
    public bool PricesIncludeTax { get; set; } = true;
    public decimal DefaultTaxRate { get; set; } = 14m;
    /// <summary>Manual discount above this percent needs a manager PIN.</summary>
    public decimal MaxCashierDiscountPercent { get; set; } = 10m;
    public bool AllowNegativeStock { get; set; }
    /// <summary>EAN-13 prefix for scale labels carrying weight in grams (PP IIIII WWWWW C).</summary>
    public string ScaleWeightPrefix { get; set; } = "21";
    /// <summary>EAN-13 prefix for scale labels carrying price in cents (PP IIIII PPPPP C).</summary>
    public string ScalePricePrefix { get; set; } = "22";
    public string? ReceiptHeader { get; set; }
    public string? ReceiptFooter { get; set; }
    /// <summary>Government e-invoicing (Saudi ZATCA). Null = off.</summary>
    public EInvoicing.EInvoicingSettings? EInvoicing { get; set; }

    public bool ZatcaEnabled => EInvoicing?.IsSaudi == true;

    public bool HasFeature(string feature) => EnabledFeatures.Contains(feature);
}

public static class Features
{
    public const string Tables = "tables";
    public const string Kitchen = "kitchen";
    public const string Modifiers = "modifiers";
    public const string Recipes = "recipes";
    public const string Variants = "variants";
    public const string WeighedItems = "weighed-items";
    public const string Expiry = "expiry";
    public const string PartNumbers = "part-numbers";
    public const string SerialNumbers = "serial-numbers";
    public const string Warranty = "warranty";
    public const string Installments = "installments";
    public const string Delivery = "delivery";

    public static List<string> DefaultsFor(BusinessProfile profile) => profile switch
    {
        BusinessProfile.Restaurant => [Tables, Kitchen, Modifiers, Recipes],
        BusinessProfile.ClothingAndToys => [Variants],
        BusinessProfile.Grocery => [WeighedItems, Expiry],
        BusinessProfile.SpareParts => [PartNumbers],
        BusinessProfile.ElectricalAndFurniture => [SerialNumbers, Warranty, Installments, Delivery],
        _ => [],
    };
}
