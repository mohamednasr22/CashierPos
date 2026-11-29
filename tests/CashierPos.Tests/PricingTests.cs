using CashierPos.Application.Pricing;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Promotions;

namespace CashierPos.Tests;

public class DiscountEngineTests
{
    private static readonly Guid Water = Guid.NewGuid();
    private static readonly Guid Juice = Guid.NewGuid();
    private static readonly Guid Drinks = Guid.NewGuid();
    private static readonly DateTimeOffset Noon = new(2026, 11, 22, 12, 0, 0, TimeSpan.FromHours(2));

    private static List<CartLine> Cart() =>
    [
        new(0, Water, Drinks, 3, 10m),  // 30
        new(1, Juice, Drinks, 1, 45m),  // 45
    ];

    [Fact]
    public void Percent_off_category_applies_to_every_matching_line()
    {
        var promo = new Promotion { Name = "Drinks 10%", Type = PromotionType.PercentOff, Scope = PromotionScope.Category, TargetId = Drinks, Value = 10 };

        var result = DiscountEngine.Calculate(Cart(), [promo], Noon);

        Assert.Equal(3m, result.LineDiscountFor(0));
        Assert.Equal(4.5m, result.LineDiscountFor(1));
        Assert.Contains("Drinks 10%", result.AppliedPromotions);
    }

    [Fact]
    public void Buy_two_get_one_free()
    {
        var promo = new Promotion { Name = "2+1 water", Type = PromotionType.BuyXGetY, Scope = PromotionScope.Product, TargetId = Water, BuyQuantity = 2, GetQuantity = 1 };

        var result = DiscountEngine.Calculate(Cart(), [promo], Noon);

        Assert.Equal(10m, result.LineDiscountFor(0));
        Assert.Equal(0m, result.LineDiscountFor(1));
    }

    [Fact]
    public void Non_stackable_promotion_with_higher_priority_blocks_the_rest()
    {
        var big = new Promotion { Name = "Water 20%", Type = PromotionType.PercentOff, Scope = PromotionScope.Product, TargetId = Water, Value = 20, Priority = 10 };
        var small = new Promotion { Name = "Drinks 10%", Type = PromotionType.PercentOff, Scope = PromotionScope.Category, TargetId = Drinks, Value = 10, Priority = 1 };

        var result = DiscountEngine.Calculate(Cart(), [small, big], Noon);

        Assert.Equal(6m, result.LineDiscountFor(0));   // only the 20%
        Assert.Equal(4.5m, result.LineDiscountFor(1)); // juice still gets the category 10%
    }

    [Fact]
    public void Stackable_promotions_combine_on_the_remaining_amount()
    {
        var a = new Promotion { Name = "A", Type = PromotionType.PercentOff, Scope = PromotionScope.Product, TargetId = Juice, Value = 10, Priority = 2, Stackable = true };
        var b = new Promotion { Name = "B", Type = PromotionType.AmountOff, Scope = PromotionScope.Product, TargetId = Juice, Value = 5, Priority = 1, Stackable = true };

        var result = DiscountEngine.Calculate(Cart(), [a, b], Noon);

        Assert.Equal(4.5m + 5m, result.LineDiscountFor(1));
    }

    [Fact]
    public void Invoice_promotion_respects_minimum_total_and_coupon()
    {
        var coupon = new Promotion { Name = "EID", Type = PromotionType.PercentOff, Scope = PromotionScope.Invoice, Value = 10, CouponCode = "EID25", MinInvoiceTotal = 50 };

        Assert.Equal(0m, DiscountEngine.Calculate(Cart(), [coupon], Noon).InvoiceDiscount);
        Assert.Equal(7.5m, DiscountEngine.Calculate(Cart(), [coupon], Noon, "eid25").InvoiceDiscount);

        coupon.MinInvoiceTotal = 100;
        Assert.Equal(0m, DiscountEngine.Calculate(Cart(), [coupon], Noon, "EID25").InvoiceDiscount);
    }

    [Fact]
    public void Happy_hour_only_applies_inside_its_daily_window()
    {
        var happyHour = new Promotion
        {
            Name = "Happy hour", Type = PromotionType.PercentOff, Scope = PromotionScope.Invoice, Value = 20,
            DailyFrom = new TimeOnly(14, 0), DailyTo = new TimeOnly(17, 0),
        };

        Assert.Equal(0m, DiscountEngine.Calculate(Cart(), [happyHour], Noon).InvoiceDiscount);
        Assert.Equal(15m, DiscountEngine.Calculate(Cart(), [happyHour], Noon.AddHours(3)).InvoiceDiscount);
    }
}

public class InvoiceCalculatorTests
{
    [Fact]
    public void Prices_including_tax_extract_the_tax()
    {
        var lines = new List<PricedLine> { new(0, 1, 114m, 14m) };

        var totals = InvoiceCalculator.Calculate(lines, DiscountResult.None, 0, pricesIncludeTax: true);

        Assert.Equal(114m, totals.Total);
        Assert.Equal(14m, totals.TaxTotal);
    }

    [Fact]
    public void Prices_excluding_tax_add_the_tax()
    {
        var lines = new List<PricedLine> { new(0, 2, 50m, 14m) };

        var totals = InvoiceCalculator.Calculate(lines, DiscountResult.None, 0, pricesIncludeTax: false);

        Assert.Equal(100m, totals.Subtotal);
        Assert.Equal(14m, totals.TaxTotal);
        Assert.Equal(114m, totals.Total);
    }

    [Fact]
    public void Manual_discount_is_spread_over_lines_without_losing_cents()
    {
        var lines = new List<PricedLine> { new(0, 1, 10m, 0m), new(1, 1, 10m, 0m), new(2, 1, 10m, 0m) };

        var totals = InvoiceCalculator.Calculate(lines, DiscountResult.None, manualDiscountPercent: 10, pricesIncludeTax: true);

        Assert.Equal(3m, totals.DiscountTotal);
        Assert.Equal(27m, totals.Total);
        Assert.Equal(3m, totals.Lines.Sum(l => l.Discount));
    }

    [Fact]
    public void Allocation_gives_the_rounding_remainder_to_the_last_line()
    {
        var shares = InvoiceCalculator.Allocate(1m, [1m, 1m, 1m]);

        Assert.Equal(1m, shares.Sum());
        Assert.Equal(new[] { 0.33m, 0.33m, 0.34m }, shares);
    }
}
