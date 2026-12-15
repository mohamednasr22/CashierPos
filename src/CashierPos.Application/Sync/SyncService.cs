using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Application.Inventory;
using CashierPos.Domain.Common;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Application.Sync;

/// <summary>
/// Server side of offline selling. Desktop terminals sell from a local copy of the catalog, number invoices
/// themselves (terminal prefix + counter) and upload shifts and invoices when the server is reachable.
/// Uploads are idempotent: sending the same invoice twice stores it once.
/// </summary>
public sealed class SyncService(IPosDbContext db, ICurrentUser user, TimeProvider clock)
{
    public async Task<CatalogSnapshotDto> CatalogAsync(CancellationToken ct)
    {
        var settings = await db.GetSettingsAsync(ct);

        var categories = await db.Categories.AsNoTracking().ToListAsync(ct);
        var products = await db.Products.AsNoTracking().Include(p => p.Barcodes).ToListAsync(ct);
        var promotions = await db.Promotions.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        var tables = await db.DiningTables.AsNoTracking().OrderBy(t => t.Number).ToListAsync(ct);
        var managers = (await db.Users.AsNoTracking().Include(u => u.Role)
                .Where(u => u.IsActive && u.PinHash != null)
                .ToListAsync(ct))
            .Where(u => u.Role is not null && u.Role.Permissions.Contains(Permissions.DiscountOverride))
            .Select(u => new SyncManagerDto(u.Id, u.UserName, u.DisplayName, u.PinHash!))
            .ToList();

        return new CatalogSnapshotDto(
            clock.GetUtcNow(),
            settings,
            categories.Select(c => new SyncCategoryDto(c.Id, c.Name, c.Translations, c.ParentId, c.IsActive)).ToList(),
            products.Select(p => p.ToDto(user.Culture)).ToList(),
            promotions,
            tables,
            managers);
    }

    public async Task<SyncUploadResult> UploadAsync(SyncUploadRequest request, CancellationToken ct)
    {
        var acceptedShifts = new List<Guid>();
        var acceptedInvoices = new List<Guid>();
        var rejected = new List<SyncRejection>();
        // 1. Shifts first: invoices point at them.
        foreach (var s in request.Shifts ?? [])
        {
            var shift = await db.Shifts.FirstOrDefaultAsync(x => x.Id == s.Id, ct);
            if (shift is null)
            {
                db.Shifts.Add(new Shift
                {
                    Id = s.Id,
                    UserId = s.UserId,
                    UserName = s.UserName,
                    TerminalCode = s.TerminalCode,
                    OpenedAt = s.OpenedAt,
                    OpeningCash = s.OpeningCash,
                    ClosedAt = s.ClosedAt,
                    ExpectedCash = s.ExpectedCash,
                    CountedCash = s.CountedCash,
                    Difference = s.Difference,
                });
            }
            else if (shift.ClosedAt is null && s.ClosedAt is not null)
            {
                shift.ClosedAt = s.ClosedAt;
                shift.ExpectedCash = s.ExpectedCash;
                shift.CountedCash = s.CountedCash;
                shift.Difference = s.Difference;
            }
            acceptedShifts.Add(s.Id);
        }

        // 2. Invoices
        var invoices = request.Invoices ?? [];
        var ids = invoices.Select(i => i.Id).ToList();
        var numbers = invoices.Select(i => i.Number).ToList();
        var existingIds = await db.Invoices.Where(i => ids.Contains(i.Id)).Select(i => i.Id).ToListAsync(ct);
        var takenNumbers = await db.Invoices.Where(i => numbers.Contains(i.Number) && !ids.Contains(i.Id)).Select(i => i.Number).ToListAsync(ct);
        var knownShifts = acceptedShifts.ToHashSet();
        var shiftIds = invoices.Select(i => i.ShiftId).Distinct().ToList();
        knownShifts.UnionWith(await db.Shifts.Where(s => shiftIds.Contains(s.Id)).Select(s => s.Id).ToListAsync(ct));

        var productIds = invoices.SelectMany(i => i.Lines).Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var warehouse = await StockLedger.DefaultWarehouseAsync(db, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        foreach (var dto in invoices)
        {
            if (existingIds.Contains(dto.Id)) { acceptedInvoices.Add(dto.Id); continue; }
            if (takenNumbers.Contains(dto.Number)) { rejected.Add(new SyncRejection(dto.Id, ErrorCodes.DuplicateName)); continue; }
            if (!knownShifts.Contains(dto.ShiftId)) { rejected.Add(new SyncRejection(dto.Id, ErrorCodes.ShiftNotOpen)); continue; }
            if (dto.Lines.Count == 0 || dto.Lines.Any(l => !products.ContainsKey(l.ProductId)))
            {
                rejected.Add(new SyncRejection(dto.Id, ErrorCodes.ProductNotFound));
                continue;
            }

            var invoice = new Invoice
            {
                Id = dto.Id,
                Number = dto.Number,
                TerminalCode = dto.TerminalCode,
                ShiftId = dto.ShiftId,
                CashierId = dto.CashierId,
                CashierName = dto.CashierName,
                IssuedAt = dto.IssuedAt,
                OrderType = dto.OrderType,
                TableNumber = dto.TableNumber,
                OrderNumber = dto.OrderNumber,
                CustomerName = dto.CustomerName,
                CustomerPhone = dto.CustomerPhone,
                Subtotal = dto.Subtotal,
                DiscountTotal = dto.DiscountTotal,
                TaxTotal = dto.TaxTotal,
                Total = dto.Total,
                Paid = dto.Paid,
                Change = dto.Change,
                ManualDiscountPercent = dto.ManualDiscountPercent,
                ApprovedBy = dto.ApprovedBy,
                AppliedPromotions = dto.AppliedPromotions ?? [],
            };

            foreach (var l in dto.Lines)
            {
                invoice.Lines.Add(new InvoiceLine
                {
                    Id = l.Id,
                    InvoiceId = invoice.Id,
                    ProductId = l.ProductId,
                    ProductName = l.ProductName,
                    Barcode = l.Barcode,
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    UnitCost = products[l.ProductId].Cost,
                    Discount = l.Discount,
                    TaxRate = l.TaxRate,
                    TaxAmount = l.TaxAmount,
                    LineTotal = l.LineTotal,
                    Note = l.Note,
                    SerialNumber = l.SerialNumber,
                });
            }
            foreach (var p in dto.Payments)
                invoice.Payments.Add(new Payment { Id = p.Id, InvoiceId = invoice.Id, Method = p.Method, Amount = p.Amount, Reference = p.Reference });

            db.Invoices.Add(invoice);

            if (dto.EInvoice is { } e)
            {
                db.EInvoiceDocuments.Add(new CashierPos.Domain.EInvoicing.EInvoiceDocument
                {
                    InvoiceId = invoice.Id,
                    InvoiceNumber = invoice.Number,
                    TerminalCode = invoice.TerminalCode,
                    Uuid = e.Uuid,
                    Counter = e.Counter,
                    PreviousHash = e.PreviousHash,
                    Hash = e.Hash,
                    Qr = e.Qr,
                    Xml = e.Xml,
                    Signed = e.Signed,
                    Kind = e.Kind,
                    // Signed invoices wait to be reported to ZATCA; unsigned ones (no certificate yet) are kept as issued.
                    Status = e.Signed ? CashierPos.Domain.EInvoicing.EInvoiceStatus.Pending : CashierPos.Domain.EInvoicing.EInvoiceStatus.NotSigned,
                    CreatedAt = e.CreatedAt,
                });
            }

            // The sale already happened at the till, so stock may go negative here.
            foreach (var l in dto.Lines)
                await StockLedger.DeductForSaleAsync(db, products[l.ProductId], l.Quantity, warehouse.Id, invoice.Number,
                    dto.CashierId, allowNegative: true, l.SerialNumber, ct);

            acceptedInvoices.Add(dto.Id);
        }

        db.AddAudit(user, "sync.upload", "Terminal", request.TerminalCode,
            $"{acceptedShifts.Count} shifts, {acceptedInvoices.Count} invoices, {rejected.Count} rejected");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new SyncUploadResult(acceptedShifts, acceptedInvoices, rejected);
    }
}
