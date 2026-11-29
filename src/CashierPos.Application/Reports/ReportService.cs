using System.Globalization;
using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Application.Reports;

public static class ReportGrouping
{
    public const string Daily = "daily";
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";

    public static string Normalize(string? groupBy) => groupBy?.Trim().ToLowerInvariant() switch
    {
        Weekly => Weekly,
        Monthly => Monthly,
        _ => Daily,
    };

    /// <summary>Default range when none is given: today, the last 4 weeks, or the last 12 months.</summary>
    public static (DateOnly From, DateOnly To) DefaultRange(string groupBy, DateOnly today) => groupBy switch
    {
        Weekly => (StartOfWeek(today).AddDays(-21), today),
        Monthly => (new DateOnly(today.Year, today.Month, 1).AddMonths(-11), today),
        _ => (today, today),
    };

    public static DateOnly StartOfWeek(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7)); // Monday

    public static (DateOnly Start, string Label) Bucket(DateOnly date, string groupBy) => groupBy switch
    {
        Weekly => (StartOfWeek(date), $"{ISOWeek.GetYear(date.ToDateTime(TimeOnly.MinValue))}-W{ISOWeek.GetWeekOfYear(date.ToDateTime(TimeOnly.MinValue)):D2}"),
        Monthly => (new DateOnly(date.Year, date.Month, 1), date.ToString("yyyy-MM", CultureInfo.InvariantCulture)),
        _ => (date, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
    };
}

/// <summary>Daily / weekly / monthly sales, payment methods, cashiers, order types, profit and best sellers.</summary>
public sealed class ReportService(IPosDbContext db, ICurrentUser user, TimeProvider clock)
{
    public DateOnly Today => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

    public async Task<SalesSummaryDto> SalesAsync(DateOnly? from, DateOnly? to, string? groupBy, CancellationToken ct)
    {
        var group = ReportGrouping.Normalize(groupBy);
        var (defaultFrom, defaultTo) = ReportGrouping.DefaultRange(group, Today);
        var start = from ?? defaultFrom;
        var end = to ?? defaultTo;
        var (startUtc, endUtc) = ToUtcRange(start, end);

        var invoices = await db.Invoices.AsNoTracking()
            .Include(i => i.Lines)
            .Include(i => i.Payments)
            .Where(i => i.IssuedAt >= startUtc && i.IssuedAt < endUtc)
            .ToListAsync(ct);

        var tz = clock.LocalTimeZone;
        var periods = invoices
            .GroupBy(i => ReportGrouping.Bucket(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(i.IssuedAt, tz).DateTime), group))
            .OrderBy(g => g.Key.Start)
            .Select(g => new SalesPeriodDto(
                g.Key.Label,
                g.Key.Start,
                InvoiceCount: g.Count(i => !i.IsReturn),
                Gross: g.Where(i => !i.IsReturn).Sum(i => i.Subtotal),
                Discounts: g.Where(i => !i.IsReturn).Sum(i => i.DiscountTotal),
                Tax: g.Sum(i => i.TaxTotal),
                Net: g.Sum(i => i.Total),
                Returns: -g.Where(i => i.IsReturn).Sum(i => i.Total)))
            .ToList();

        decimal? profit = user.HasPermission(Permissions.ReportsProfit)
            ? invoices.SelectMany(i => i.Lines).Sum(l => l.LineTotal - l.TaxAmount - l.UnitCost * l.Quantity)
            : null;

        // Net cash = cash received minus change handed back.
        var byMethod = invoices.SelectMany(i => i.Payments)
            .GroupBy(p => p.Method)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        if (byMethod.ContainsKey(PaymentMethod.Cash))
            byMethod[PaymentMethod.Cash] -= invoices.Where(i => !i.IsReturn).Sum(i => i.Change);

        return new SalesSummaryDto(
            start, end, group,
            InvoiceCount: invoices.Count(i => !i.IsReturn),
            Gross: invoices.Where(i => !i.IsReturn).Sum(i => i.Subtotal),
            Discounts: invoices.Where(i => !i.IsReturn).Sum(i => i.DiscountTotal),
            Tax: invoices.Sum(i => i.TaxTotal),
            Net: invoices.Sum(i => i.Total),
            Returns: -invoices.Where(i => i.IsReturn).Sum(i => i.Total),
            Profit: profit,
            Periods: periods,
            ByPaymentMethod: byMethod,
            ByCashier: invoices.GroupBy(i => i.CashierName).ToDictionary(g => g.Key, g => g.Sum(i => i.Total)),
            ByOrderType: invoices.GroupBy(i => i.OrderType).ToDictionary(g => g.Key, g => g.Sum(i => i.Total)));
    }

    public async Task<IReadOnlyList<TopProductDto>> TopProductsAsync(DateOnly? from, DateOnly? to, int take, CancellationToken ct)
    {
        var start = from ?? Today.AddDays(-29);
        var end = to ?? Today;
        var (startUtc, endUtc) = ToUtcRange(start, end);

        return await db.InvoiceLines
            .Where(l => db.Invoices.Any(i => i.Id == l.InvoiceId && !i.IsReturn && i.IssuedAt >= startUtc && i.IssuedAt < endUtc))
            .GroupBy(l => new { l.ProductId, l.ProductName })
            .OrderByDescending(g => g.Sum(l => l.LineTotal))
            .Take(Math.Clamp(take, 1, 100))
            .Select(g => new TopProductDto(g.Key.ProductId, g.Key.ProductName, g.Sum(l => l.Quantity - l.ReturnedQuantity), g.Sum(l => l.LineTotal)))
            .ToListAsync(ct);
    }

    private (DateTimeOffset StartUtc, DateTimeOffset EndUtc) ToUtcRange(DateOnly from, DateOnly to)
    {
        var tz = clock.LocalTimeZone;
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), tz);
        return (new DateTimeOffset(startUtc, TimeSpan.Zero), new DateTimeOffset(endUtc, TimeSpan.Zero));
    }
}
