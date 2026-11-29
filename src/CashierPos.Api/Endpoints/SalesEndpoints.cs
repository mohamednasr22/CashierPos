using System.Globalization;
using System.Text;
using CashierPos.Api.Security;
using CashierPos.Application;
using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Application.Sales;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace CashierPos.Api.Endpoints;

public static class SalesEndpoints
{
    public static RouteGroupBuilder MapSalesEndpoints(this RouteGroupBuilder api)
    {
        // ----- Checkout -----
        api.MapPost("/sales/checkout", async (CheckoutRequest request, CheckoutService checkout, CancellationToken ct) =>
        {
            var invoice = await checkout.CheckoutAsync(request, ct);
            return TypedResults.Created($"/api/invoices/{invoice.Id}", invoice);
        }).WithTags("Sales").RequirePermission(Permissions.SalesCheckout);

        // ----- Invoices (saved automatically, read-only) -----
        var invoices = api.MapGroup("/invoices").WithTags("Sales").RequireAuthorization();

        invoices.MapGet("/", async (DateOnly? from, DateOnly? to, string? number, bool? returnsOnly, int? page, int? pageSize,
            IPosDbContext db, ICurrentUser me, TimeProvider clock, CancellationToken ct) =>
        {
            var tz = clock.LocalTimeZone;
            var query = db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments).AsQueryable();
            if (!me.HasPermission(Permissions.SalesViewAll)) query = query.Where(i => i.CashierId == me.UserId);
            if (from is { } f) { var start = ToUtc(f, tz); query = query.Where(i => i.IssuedAt >= start); }
            if (to is { } t) { var end = ToUtc(t.AddDays(1), tz); query = query.Where(i => i.IssuedAt < end); }
            if (!string.IsNullOrWhiteSpace(number)) query = query.Where(i => i.Number.Contains(number));
            if (returnsOnly ?? false) query = query.Where(i => i.IsReturn);

            var size = Math.Clamp(pageSize ?? 50, 1, 200);
            var skip = (Math.Max(page ?? 1, 1) - 1) * size;
            var items = await query.OrderByDescending(i => i.IssuedAt).Skip(skip).Take(size).AsSplitQuery().ToListAsync(ct);
            return TypedResults.Ok(items.Select(i => i.ToDto()).ToList());
        });

        invoices.MapGet("/{id:guid}", async (Guid id, IPosDbContext db, CancellationToken ct) =>
        {
            var invoice = await db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
                              .FirstOrDefaultAsync(i => i.Id == id, ct)
                          ?? throw new DomainException(ErrorCodes.NotFound, id);
            return TypedResults.Ok(invoice.ToDto());
        });

        invoices.MapGet("/by-number/{number}", async (string number, IPosDbContext db, CancellationToken ct) =>
        {
            var invoice = await db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
                              .FirstOrDefaultAsync(i => i.Number == number, ct)
                          ?? throw new DomainException(ErrorCodes.NotFound, number);
            return TypedResults.Ok(invoice.ToDto());
        });

        // Plain-text receipt for 80 mm printers (42 characters per line), in the caller's language. Reprint any time.
        invoices.MapGet("/{id:guid}/receipt", async (Guid id, IPosDbContext db, IStringLocalizer<SharedResource> text, TimeProvider clock, CancellationToken ct) =>
        {
            var invoice = await db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
                              .FirstOrDefaultAsync(i => i.Id == id, ct)
                          ?? throw new DomainException(ErrorCodes.NotFound, id);
            var settings = await db.GetSettingsAsync(ct);
            return TypedResults.Text(ReceiptFormatter.Format(invoice.ToDto(), settings, text, clock.LocalTimeZone), "text/plain; charset=utf-8");
        });

        invoices.MapPost("/{id:guid}/returns", async (Guid id, ReturnRequest request, CheckoutService checkout, CancellationToken ct) =>
        {
            var refund = await checkout.ReturnAsync(id, request, ct);
            return TypedResults.Created($"/api/invoices/{refund.Id}", refund);
        }).RequirePermission(Permissions.SalesReturn);

        // ----- Shifts -----
        var shifts = api.MapGroup("/shifts").WithTags("Shifts").RequirePermission(Permissions.ShiftManage);

        shifts.MapPost("/open", async (OpenShiftRequest r, ShiftService service, CancellationToken ct) =>
            TypedResults.Ok(await service.OpenAsync(r, ct)));

        shifts.MapGet("/current", async (ShiftService service, CancellationToken ct) =>
            await service.CurrentAsync(ct) is { } report
                ? Results.Ok(report)
                : Results.NoContent());

        // X-report: current figures without closing.
        shifts.MapGet("/{id:guid}/report", async (Guid id, ShiftService service, CancellationToken ct) =>
            TypedResults.Ok(await service.ReportAsync(id, ct)));

        // Z-report: close the shift with the counted cash.
        shifts.MapPost("/close", async (CloseShiftRequest r, ShiftService service, CancellationToken ct) =>
            TypedResults.Ok(await service.CloseAsync(r, ct)));

        return api;
    }

    private static DateTimeOffset ToUtc(DateOnly date, TimeZoneInfo tz) =>
        new(TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(TimeOnly.MinValue), tz), TimeSpan.Zero);
}

public static class ReceiptFormatter
{
    private const int Width = 42;

    public static string Format(InvoiceDto invoice, StoreSettings settings, IStringLocalizer<SharedResource> text, TimeZoneInfo tz)
    {
        var culture = CultureInfo.CurrentCulture;
        string Money(decimal v) => v.ToString("N2", culture);
        var sb = new StringBuilder();

        Center(sb, settings.StoreName);
        if (!string.IsNullOrWhiteSpace(settings.ReceiptHeader)) Center(sb, settings.ReceiptHeader);
        sb.AppendLine(new string('=', Width));

        Pair(sb, text[invoice.IsReturn ? "Receipt.Return" : "Receipt.Invoice"], invoice.Number);
        if (invoice.OriginalInvoiceNumber is not null) Pair(sb, text["Receipt.Original"], invoice.OriginalInvoiceNumber);
        Pair(sb, text["Receipt.Date"], TimeZoneInfo.ConvertTime(invoice.IssuedAt, tz).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        Pair(sb, text["Receipt.Cashier"], invoice.CashierName);
        if (invoice.OrderType != OrderType.Retail) Pair(sb, text[$"OrderType.{invoice.OrderType}"], "");
        if (invoice.TableNumber is not null) Pair(sb, text["Receipt.Table"], invoice.TableNumber);
        if (invoice.OrderType == OrderType.Takeaway && invoice.OrderNumber is { } n) Pair(sb, text["Receipt.Order"], $"#{n}");
        if (!string.IsNullOrWhiteSpace(invoice.CustomerName)) Pair(sb, text["Receipt.Customer"], invoice.CustomerName);
        sb.AppendLine(new string('-', Width));

        foreach (var line in invoice.Lines)
        {
            sb.AppendLine(Truncate(line.ProductName, Width));
            Pair(sb, $"  {line.Quantity.ToString("0.###", culture)} x {Money(line.UnitPrice)}", Money(line.LineTotal));
            if (line.Discount != 0) Pair(sb, $"  {text["Receipt.Discount"]}", "-" + Money(Math.Abs(line.Discount)));
            if (!string.IsNullOrWhiteSpace(line.Note)) sb.AppendLine("  " + Truncate(line.Note, Width - 2));
        }

        sb.AppendLine(new string('-', Width));
        Pair(sb, text["Receipt.Subtotal"], Money(invoice.Subtotal));
        if (invoice.DiscountTotal != 0) Pair(sb, text["Receipt.Discount"], "-" + Money(Math.Abs(invoice.DiscountTotal)));
        Pair(sb, text["Receipt.Tax"], Money(invoice.TaxTotal));
        Pair(sb, text["Receipt.Total"], $"{Money(invoice.Total)} {settings.Currency}");
        foreach (var p in invoice.Payments) Pair(sb, text[$"PaymentMethod.{p.Method}"], Money(p.Amount));
        if (invoice.Change > 0) Pair(sb, text["Receipt.Change"], Money(invoice.Change));
        sb.AppendLine(new string('=', Width));

        Center(sb, settings.ReceiptFooter ?? text["Receipt.ThankYou"]);
        return sb.ToString();
    }

    private static void Pair(StringBuilder sb, string left, string right)
    {
        var space = Width - right.Length - 1;
        sb.Append(Truncate(left, Math.Max(space, 1)).PadRight(Math.Max(space, 1))).Append(' ').AppendLine(right);
    }

    private static void Center(StringBuilder sb, string value)
    {
        var v = Truncate(value, Width);
        sb.AppendLine(v.PadLeft((Width + v.Length) / 2));
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
