namespace CashierPos.Application.Pricing;

public static class Money
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed record PricedLine(int Index, decimal Quantity, decimal UnitPrice, decimal TaxRate);

public sealed record CalculatedLine(int Index, decimal Gross, decimal Discount, decimal TaxAmount, decimal NetTotal);

public sealed record InvoiceTotals(IReadOnlyList<CalculatedLine> Lines, decimal Subtotal, decimal DiscountTotal, decimal TaxTotal, decimal Total);

/// <summary>
/// Turns priced lines plus discounts into final amounts.
/// Invoice-level discounts (promotions and the cashier's manual %) are spread over the lines in proportion
/// to their value, so tax is always calculated on what the customer actually pays.
/// </summary>
public static class InvoiceCalculator
{
    public static InvoiceTotals Calculate(IReadOnlyList<PricedLine> lines, DiscountResult discounts, decimal manualDiscountPercent, bool pricesIncludeTax)
    {
        var gross = lines.Select(l => Money.Round(l.Quantity * l.UnitPrice)).ToArray();
        var lineDiscount = lines.Select(l => discounts.LineDiscountFor(l.Index)).ToArray();
        var afterLine = gross.Select((g, i) => g - lineDiscount[i]).ToArray();
        var invoiceBase = afterLine.Sum();

        var invoiceDiscount = discounts.InvoiceDiscount;
        if (manualDiscountPercent > 0)
            invoiceDiscount += Money.Round((invoiceBase - invoiceDiscount) * manualDiscountPercent / 100m);
        invoiceDiscount = Math.Clamp(invoiceDiscount, 0m, Math.Max(invoiceBase, 0m));

        var allocated = Allocate(invoiceDiscount, afterLine);
        var result = new List<CalculatedLine>(lines.Count);

        for (var i = 0; i < lines.Count; i++)
        {
            var discount = lineDiscount[i] + allocated[i];
            var taxable = gross[i] - discount;
            var rate = lines[i].TaxRate / 100m;

            decimal tax, net;
            if (pricesIncludeTax)
            {
                tax = Money.Round(taxable - taxable / (1m + rate));
                net = taxable;
            }
            else
            {
                tax = Money.Round(taxable * rate);
                net = taxable + tax;
            }
            result.Add(new CalculatedLine(lines[i].Index, gross[i], discount, tax, net));
        }

        return new InvoiceTotals(
            result,
            Subtotal: gross.Sum(),
            DiscountTotal: result.Sum(l => l.Discount),
            TaxTotal: result.Sum(l => l.TaxAmount),
            Total: result.Sum(l => l.NetTotal));
    }

    /// <summary>Splits <paramref name="amount"/> by weight; the last line takes the rounding remainder.</summary>
    internal static decimal[] Allocate(decimal amount, decimal[] weights)
    {
        var shares = new decimal[weights.Length];
        var totalWeight = weights.Where(w => w > 0).Sum();
        if (amount <= 0 || totalWeight <= 0) return shares;

        var lastIndex = Array.FindLastIndex(weights, w => w > 0);
        var given = 0m;
        for (var i = 0; i < weights.Length; i++)
        {
            if (weights[i] <= 0) continue;
            shares[i] = i == lastIndex ? amount - given : Money.Round(amount * weights[i] / totalWeight);
            given += shares[i];
        }
        return shares;
    }
}
