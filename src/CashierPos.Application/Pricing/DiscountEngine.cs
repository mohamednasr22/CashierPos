using CashierPos.Domain.Enums;
using CashierPos.Domain.Promotions;

namespace CashierPos.Application.Pricing;

public sealed record CartLine(int Index, Guid ProductId, Guid? CategoryId, decimal Quantity, decimal UnitPrice);

public sealed record LineDiscount(int Index, decimal Amount, string PromotionName);

public sealed record DiscountResult(IReadOnlyList<LineDiscount> LineDiscounts, decimal InvoiceDiscount, IReadOnlyList<string> AppliedPromotions)
{
    public static readonly DiscountResult None = new([], 0m, []);

    public decimal LineDiscountFor(int index) => LineDiscounts.Where(d => d.Index == index).Sum(d => d.Amount);
}

/// <summary>
/// Applies promotions to a cart. Pure and deterministic, so it is easy to unit test.
/// Order: line promotions (product/category) by priority, then invoice promotions on what is left.
/// Stacking: a line or invoice that received a non-stackable promotion gets nothing else,
/// and a non-stackable promotion is skipped where something was already applied.
/// </summary>
public static class DiscountEngine
{
    public static DiscountResult Calculate(IReadOnlyList<CartLine> lines, IEnumerable<Promotion> promotions, DateTimeOffset localNow, string? couponCode = null)
    {
        var active = promotions
            .Where(p => p.IsActiveAt(localNow))
            .Where(p => p.CouponCode is null || string.Equals(p.CouponCode, couponCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();

        var lineDiscounts = new List<LineDiscount>();
        var applied = new List<string>();
        var touched = new HashSet<int>();
        var locked = new HashSet<int>();

        foreach (var promo in active.Where(p => p.Scope != PromotionScope.Invoice))
        {
            foreach (var line in lines.Where(l => Matches(promo, l)))
            {
                if (locked.Contains(line.Index)) continue;
                if (!promo.Stackable && touched.Contains(line.Index)) continue;

                var gross = Money.Round(line.Quantity * line.UnitPrice);
                var remaining = gross - lineDiscounts.Where(d => d.Index == line.Index).Sum(d => d.Amount);
                if (remaining <= 0) continue;

                var amount = promo.Type switch
                {
                    PromotionType.PercentOff => Money.Round(remaining * promo.Value / 100m),
                    PromotionType.AmountOff => Money.Round(promo.Value * line.Quantity),
                    PromotionType.BuyXGetY => BuyXGetY(promo, line),
                    _ => 0m,
                };
                amount = Math.Min(amount, remaining);
                if (amount <= 0) continue;

                lineDiscounts.Add(new LineDiscount(line.Index, amount, promo.Name));
                touched.Add(line.Index);
                if (!promo.Stackable) locked.Add(line.Index);
                if (!applied.Contains(promo.Name)) applied.Add(promo.Name);
            }
        }

        var afterLines = lines.Sum(l => Money.Round(l.Quantity * l.UnitPrice)) - lineDiscounts.Sum(d => d.Amount);
        var invoiceDiscount = 0m;
        var invoiceLocked = false;

        foreach (var promo in active.Where(p => p.Scope == PromotionScope.Invoice && p.Type != PromotionType.BuyXGetY))
        {
            if (invoiceLocked) break;
            if (!promo.Stackable && invoiceDiscount > 0) continue;
            if (promo.MinInvoiceTotal is { } min && afterLines < min) continue;

            var remaining = afterLines - invoiceDiscount;
            if (remaining <= 0) break;

            var amount = promo.Type == PromotionType.PercentOff
                ? Money.Round(remaining * promo.Value / 100m)
                : Money.Round(promo.Value);
            amount = Math.Min(amount, remaining);
            if (amount <= 0) continue;

            invoiceDiscount += amount;
            if (!applied.Contains(promo.Name)) applied.Add(promo.Name);
            if (!promo.Stackable) invoiceLocked = true;
        }

        return new DiscountResult(lineDiscounts, invoiceDiscount, applied);
    }

    private static bool Matches(Promotion promo, CartLine line) => promo.Scope switch
    {
        PromotionScope.Product => promo.TargetId == line.ProductId,
        PromotionScope.Category => promo.TargetId is not null && promo.TargetId == line.CategoryId,
        _ => false,
    };

    private static decimal BuyXGetY(Promotion promo, CartLine line)
    {
        if (promo.BuyQuantity <= 0 || promo.GetQuantity <= 0) return 0m;
        var groupSize = promo.BuyQuantity + promo.GetQuantity;
        var freeUnits = Math.Floor(line.Quantity / groupSize) * promo.GetQuantity;
        var percent = promo.Value > 0 ? promo.Value : 100m;
        return Money.Round(freeUnits * line.UnitPrice * percent / 100m);
    }
}
