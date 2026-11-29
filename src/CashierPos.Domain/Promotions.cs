using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;

namespace CashierPos.Domain.Promotions;

/// <summary>
/// One offer rule. Examples:
/// 10% off a category; 5 EGP off each unit of a product; buy 2 get 1 free;
/// 15% off invoices over 500 between 14:00 and 17:00 (happy hour); coupon "EID25".
/// Higher <see cref="Priority"/> is applied first. A non-stackable promotion never combines with another
/// promotion on the same line (or, for invoice scope, with another invoice promotion).
/// </summary>
public sealed class Promotion : Entity
{
    public string Name { get; set; } = "";
    public PromotionType Type { get; set; }
    public PromotionScope Scope { get; set; }
    /// <summary>Product or category id, depending on <see cref="Scope"/>. Null for invoice scope.</summary>
    public Guid? TargetId { get; set; }
    /// <summary>Percent for PercentOff, amount per unit (or per invoice) for AmountOff, percent off the free items for BuyXGetY (100 = free).</summary>
    public decimal Value { get; set; }
    public int BuyQuantity { get; set; }
    public int GetQuantity { get; set; }
    public DateTimeOffset? StartsAt { get; set; }
    public DateTimeOffset? EndsAt { get; set; }
    public TimeOnly? DailyFrom { get; set; }
    public TimeOnly? DailyTo { get; set; }
    public decimal? MinInvoiceTotal { get; set; }
    public string? CouponCode { get; set; }
    public int Priority { get; set; }
    public bool Stackable { get; set; }
    public bool IsActive { get; set; } = true;

    /// <param name="localNow">Store local time, so daily windows such as happy hour match the clock on the wall.</param>
    public bool IsActiveAt(DateTimeOffset localNow)
    {
        if (!IsActive) return false;
        if (StartsAt is { } start && localNow < start) return false;
        if (EndsAt is { } end && localNow > end) return false;
        if (DailyFrom is { } from && DailyTo is { } to)
        {
            var time = TimeOnly.FromDateTime(localNow.DateTime);
            var inWindow = from <= to
                ? time >= from && time <= to
                : time >= from || time <= to; // window crosses midnight
            if (!inWindow) return false;
        }
        return true;
    }
}
