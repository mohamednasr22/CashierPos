using System.Globalization;

namespace CashierPos.Domain.Barcodes;

public static class Ean13
{
    public static int CheckDigit(string first12)
    {
        if (first12.Length != 12 || !first12.All(char.IsAsciiDigit))
            throw new ArgumentException("Expected exactly 12 digits.", nameof(first12));

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            var digit = first12[i] - '0';
            sum += i % 2 == 0 ? digit : digit * 3;
        }
        return (10 - sum % 10) % 10;
    }

    public static bool IsValid(string? code) =>
        code is { Length: 13 } && code.All(char.IsAsciiDigit) && CheckDigit(code[..12]) == code[12] - '0';

    public static string Create(string first12) => first12 + CheckDigit(first12).ToString(CultureInfo.InvariantCulture);

    /// <summary>In-store code for items without a manufacturer barcode: "29" + 10 digits + check digit.</summary>
    public static string InStore(long sequence) =>
        Create("29" + (sequence % 10_000_000_000L).ToString("D10", CultureInfo.InvariantCulture));
}

/// <summary>
/// Label printed by a weighing scale: PP IIIII VVVVV C
/// (prefix, 5-digit item code, 5-digit value, check digit).
/// The value is grams for the weight prefix or cents for the price prefix.
/// </summary>
public sealed record ScaleBarcode(string ItemCode, decimal? WeightKg, decimal? Price)
{
    public static bool TryParse(string code, string weightPrefix, string pricePrefix, out ScaleBarcode? result)
    {
        result = null;
        if (!Ean13.IsValid(code)) return false;

        var prefix = code[..2];
        var itemCode = code.Substring(2, 5);
        var value = int.Parse(code.Substring(7, 5), CultureInfo.InvariantCulture);

        if (prefix == weightPrefix)
        {
            result = new ScaleBarcode(itemCode, value / 1000m, null);
            return true;
        }
        if (prefix == pricePrefix)
        {
            result = new ScaleBarcode(itemCode, null, value / 100m);
            return true;
        }
        return false;
    }
}
