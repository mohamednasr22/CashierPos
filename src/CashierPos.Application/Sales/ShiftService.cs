using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Application.Sales;

/// <summary>Cash drawer shifts: open with a float, X-report any time, Z-report on close with the counted cash.</summary>
public sealed class ShiftService(IPosDbContext db, ICurrentUser user, TimeProvider clock)
{
    public async Task<ShiftReportDto> OpenAsync(OpenShiftRequest request, CancellationToken ct)
    {
        if (request.OpeningCash < 0) throw new DomainException(ErrorCodes.InvalidAmount);
        if (await FindOpenAsync(ct) is not null) throw new DomainException(ErrorCodes.ShiftAlreadyOpen);

        var shift = new Shift
        {
            UserId = user.UserId,
            UserName = user.UserName,
            TerminalCode = user.TerminalCode,
            OpenedAt = clock.GetUtcNow(),
            OpeningCash = request.OpeningCash,
        };
        db.Shifts.Add(shift);
        db.AddAudit(user, "shift.open", nameof(Shift), shift.Id, $"opening cash {request.OpeningCash}");
        await db.SaveChangesAsync(ct);
        return await BuildReportAsync(shift, ct);
    }

    public async Task<ShiftReportDto?> CurrentAsync(CancellationToken ct) =>
        await FindOpenAsync(ct) is { } shift ? await BuildReportAsync(shift, ct) : null;

    /// <summary>Z-report: closes the shift and records the difference between expected and counted cash.</summary>
    public async Task<ShiftReportDto> CloseAsync(CloseShiftRequest request, CancellationToken ct)
    {
        if (request.CountedCash < 0) throw new DomainException(ErrorCodes.InvalidAmount);
        var shift = await FindOpenAsync(ct) ?? throw new DomainException(ErrorCodes.ShiftNotOpen);

        var report = await BuildReportAsync(shift, ct);
        shift.ClosedAt = clock.GetUtcNow();
        shift.ExpectedCash = report.ExpectedCash;
        shift.CountedCash = request.CountedCash;
        shift.Difference = request.CountedCash - report.ExpectedCash;

        db.AddAudit(user, "shift.close", nameof(Shift), shift.Id, $"expected {report.ExpectedCash}, counted {request.CountedCash}");
        await db.SaveChangesAsync(ct);
        return await BuildReportAsync(shift, ct);
    }

    public async Task<ShiftReportDto> ReportAsync(Guid shiftId, CancellationToken ct)
    {
        var shift = await db.Shifts.FirstOrDefaultAsync(s => s.Id == shiftId, ct)
                    ?? throw new DomainException(ErrorCodes.NotFound, shiftId);
        return await BuildReportAsync(shift, ct);
    }

    private Task<Shift?> FindOpenAsync(CancellationToken ct) =>
        db.Shifts.FirstOrDefaultAsync(s => s.UserId == user.UserId && s.TerminalCode == user.TerminalCode && s.ClosedAt == null, ct);

    private async Task<ShiftReportDto> BuildReportAsync(Shift shift, CancellationToken ct)
    {
        var invoices = await db.Invoices.AsNoTracking()
            .Include(i => i.Payments)
            .Where(i => i.ShiftId == shift.Id)
            .ToListAsync(ct);

        var sales = invoices.Where(i => !i.IsReturn).ToList();
        var returns = invoices.Where(i => i.IsReturn).ToList();

        var byMethod = invoices.SelectMany(i => i.Payments)
            .GroupBy(p => p.Method)
            .ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));

        // Change handed back comes out of the cash drawer.
        var cashNet = byMethod.GetValueOrDefault(PaymentMethod.Cash) - sales.Sum(i => i.Change);
        if (byMethod.ContainsKey(PaymentMethod.Cash)) byMethod[PaymentMethod.Cash] = cashNet;

        return new ShiftReportDto(
            shift.Id, shift.UserName, shift.TerminalCode, shift.OpenedAt, shift.ClosedAt, shift.OpeningCash,
            InvoiceCount: sales.Count,
            ReturnCount: returns.Count,
            GrossSales: sales.Sum(i => i.Subtotal),
            Discounts: sales.Sum(i => i.DiscountTotal),
            Tax: invoices.Sum(i => i.TaxTotal),
            NetSales: invoices.Sum(i => i.Total),
            Returns: -returns.Sum(i => i.Total),
            ByPaymentMethod: byMethod,
            ExpectedCash: shift.OpeningCash + cashNet,
            CountedCash: shift.CountedCash,
            Difference: shift.Difference);
    }
}
