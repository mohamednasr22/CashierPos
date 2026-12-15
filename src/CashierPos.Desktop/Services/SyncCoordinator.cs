using CashierPos.Application.Contracts;
using CashierPos.Desktop.Data;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Desktop.Services;

public sealed record SyncStatus(bool Online, int Pending, int Failed, DateTimeOffset? LastSync, string? Error);

/// <summary>
/// Background sync: every 30 seconds uploads shifts and invoices from the outbox; every 5 minutes (or on demand)
/// downloads the catalog. Failures just mean "offline" — the till keeps selling from the local database.
/// </summary>
public sealed class SyncCoordinator(ApiClient api, CatalogCache catalog, TerminalConfig config) : IDisposable
{
    private static readonly TimeSpan PushInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CatalogInterval = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim gate = new(1, 1);
    private CancellationTokenSource? loop;

    public event Action<SyncStatus>? StatusChanged;

    public SyncStatus Status { get; private set; } = new(false, 0, 0, null, null);

    public void Start()
    {
        Stop();
        loop = new CancellationTokenSource();
        var token = loop.Token;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(PushInterval);
            await SyncNowAsync(pullCatalog: true);
            while (await timer.WaitForNextTickAsync(token))
                await SyncNowAsync(pullCatalog: config.LastCatalogSync is null || DateTimeOffset.UtcNow - config.LastCatalogSync > CatalogInterval);
        }, token);
    }

    public void Stop()
    {
        loop?.Cancel();
        loop?.Dispose();
        loop = null;
    }

    public async Task SyncNowAsync(bool pullCatalog)
    {
        if (!await gate.WaitAsync(0)) return;
        try
        {
            if (api.Token is null)
            {
                await PublishAsync(false, "Sign in online to sync.");
                return;
            }

            await PushAsync();
            if (pullCatalog) await PullCatalogAsync();
            await PublishAsync(true, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            await PublishAsync(false, ex.Message);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Downloads the catalog and replaces the local copy (tables keep their local free/occupied status).</summary>
    public async Task PullCatalogAsync()
    {
        var snapshot = await api.GetCatalogAsync();

        await using (var db = LocalDbContext.Create())
        {
            await using var tx = await db.Database.BeginTransactionAsync();

            await db.ProductBarcodes.ExecuteDeleteAsync();
            await db.Products.ExecuteDeleteAsync();
            await db.Categories.ExecuteDeleteAsync();
            await db.Promotions.ExecuteDeleteAsync();
            await db.Managers.ExecuteDeleteAsync();
            await db.StoreSettings.ExecuteDeleteAsync();

            db.StoreSettings.Add(snapshot.Settings);
            db.Categories.AddRange(snapshot.Categories.Select(c => new Category
            {
                Id = c.Id, Name = c.Name, Translations = [.. c.Translations], ParentId = c.ParentId, IsActive = c.IsActive,
            }));
            db.Products.AddRange(snapshot.Products.Select(ToProduct));
            db.Promotions.AddRange(snapshot.Promotions);
            db.Managers.AddRange(snapshot.Managers.Select(m => new LocalManager { Id = m.Id, UserName = m.UserName, DisplayName = m.DisplayName, PinHash = m.PinHash }));

            var localTables = await db.DiningTables.ToListAsync();
            foreach (var t in snapshot.Tables)
            {
                var local = localTables.FirstOrDefault(x => x.Id == t.Id);
                if (local is null)
                {
                    db.DiningTables.Add(new DiningTable { Id = t.Id, Number = t.Number, Area = t.Area, Seats = t.Seats, Status = TableStatus.Free });
                }
                else
                {
                    local.Number = t.Number;
                    local.Area = t.Area;
                    local.Seats = t.Seats;
                }
            }

            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }

        config.LastCatalogSync = DateTimeOffset.UtcNow;
        await config.SaveAsync();
        await catalog.LoadAsync();
    }

    /// <summary>Uploads pending shifts and invoices in batches. Accepted items are marked sent; refused ones are flagged.</summary>
    public async Task PushAsync()
    {
        await using var db = LocalDbContext.Create();
        var pending = await db.Outbox.Where(o => o.SentAt == null && !o.Failed).OrderBy(o => o.Id).Take(100).ToListAsync();
        if (pending.Count == 0) return;

        var invoiceIds = pending.Where(o => o.Kind == OutboxItem.InvoiceKind).Select(o => o.EntityId).ToList();
        var invoices = await db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
            .Where(i => invoiceIds.Contains(i.Id)).ToListAsync();
        var einvoices = await db.EInvoiceDocuments.AsNoTracking().Where(d => invoiceIds.Contains(d.InvoiceId))
            .ToDictionaryAsync(d => d.InvoiceId);

        // Always send the shifts the invoices belong to, so the server can link them (it ignores duplicates).
        var shiftIds = pending.Where(o => o.Kind == OutboxItem.ShiftKind).Select(o => o.EntityId)
            .Concat(invoices.Select(i => i.ShiftId)).Distinct().ToList();
        var shifts = await db.Shifts.AsNoTracking().Where(s => shiftIds.Contains(s.Id)).ToListAsync();

        var request = new SyncUploadRequest(
            config.TerminalCode,
            shifts.Select(ToDto).ToList(),
            invoices.Select(i => ToDto(i, einvoices.GetValueOrDefault(i.Id))).ToList());

        var result = await api.UploadAsync(request);
        var now = DateTimeOffset.UtcNow;

        foreach (var item in pending)
        {
            item.Attempts++;
            var rejection = result.Rejected.FirstOrDefault(r => r.Id == item.EntityId);
            if (rejection is not null)
            {
                item.Failed = true;
                item.LastError = rejection.Code;
            }
            else if (item.Kind == OutboxItem.ShiftKind ? result.AcceptedShifts.Contains(item.EntityId) : result.AcceptedInvoices.Contains(item.EntityId))
            {
                item.SentAt = now;
            }
            else if (item.Kind == OutboxItem.InvoiceKind && invoices.All(i => i.Id != item.EntityId))
            {
                item.Failed = true;
                item.LastError = "missing locally";
            }
        }
        await db.SaveChangesAsync();
    }

    public async Task<(int Pending, int Failed)> CountsAsync()
    {
        await using var db = LocalDbContext.Create();
        var pending = await db.Outbox.CountAsync(o => o.SentAt == null && !o.Failed);
        var failed = await db.Outbox.CountAsync(o => o.Failed);
        return (pending, failed);
    }

    private async Task PublishAsync(bool online, string? error)
    {
        var (pending, failed) = await CountsAsync();
        Status = new SyncStatus(online, pending, failed, online ? DateTimeOffset.Now : Status.LastSync, error);
        StatusChanged?.Invoke(Status);
    }

    private static Product ToProduct(ProductDto p)
    {
        var product = new Product
        {
            Id = p.Id, Sku = p.Sku, Name = p.Name, Translations = [.. p.Translations], CategoryId = p.CategoryId,
            Unit = p.Unit, Price = p.Price, Cost = p.Cost, TaxRate = p.TaxRate, TrackStock = p.TrackStock,
            ReorderLevel = p.ReorderLevel, IsActive = p.IsActive, IsWeighed = p.IsWeighed, ScaleCode = p.ScaleCode,
            TrackExpiry = p.TrackExpiry, ParentProductId = p.ParentProductId, Size = p.Size, Color = p.Color,
            PartNumber = p.PartNumber, Compatibility = p.Compatibility, TrackSerial = p.TrackSerial, WarrantyMonths = p.WarrantyMonths,
        };
        foreach (var code in p.Barcodes.Distinct())
            product.Barcodes.Add(new ProductBarcode { ProductId = p.Id, Code = code });
        return product;
    }

    private static SyncShiftDto ToDto(Shift s) => new(
        s.Id, s.UserId, s.UserName, s.TerminalCode, s.OpenedAt, s.OpeningCash, s.ClosedAt, s.ExpectedCash, s.CountedCash, s.Difference);

    private static SyncInvoiceDto ToDto(Invoice i, CashierPos.Domain.EInvoicing.EInvoiceDocument? e) => new(
        i.Id, i.Number, i.TerminalCode, i.ShiftId, i.CashierId, i.CashierName, i.IssuedAt, i.OrderType, i.TableNumber, i.OrderNumber,
        i.CustomerName, i.CustomerPhone, i.Subtotal, i.DiscountTotal, i.TaxTotal, i.Total, i.Paid, i.Change, i.ManualDiscountPercent,
        i.ApprovedBy, i.AppliedPromotions,
        i.Lines.Select(l => new SyncInvoiceLineDto(l.Id, l.ProductId, l.ProductName, l.Barcode, l.Quantity, l.UnitPrice, l.Discount,
            l.TaxRate, l.TaxAmount, l.LineTotal, l.Note, l.SerialNumber)).ToList(),
        i.Payments.Select(p => new SyncPaymentDto(p.Id, p.Method, p.Amount, p.Reference)).ToList(),
        e is null ? null : new SyncEInvoiceDto(e.Uuid, e.Counter, e.PreviousHash, e.Hash, e.Qr, e.Xml, e.Signed, e.Kind, e.CreatedAt));

    public void Dispose()
    {
        Stop();
        gate.Dispose();
    }
}
