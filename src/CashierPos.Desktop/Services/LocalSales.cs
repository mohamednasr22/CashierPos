using CashierPos.Application.Contracts;
using CashierPos.Application.Pricing;
using CashierPos.Desktop.Data;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Desktop.Services;

public sealed record CartItem(Guid ProductId, decimal Quantity, decimal UnitPrice, string? Note = null, string? Barcode = null);

public sealed record OrderContext(
    OrderType Type, Guid? RestaurantOrderId = null, string? TableNumber = null, int? OrderNumber = null,
    string? CustomerName = null, string? CustomerPhone = null);

public sealed record CartPreview(InvoiceTotals Totals, DiscountResult Discounts);

/// <summary>
/// Sells on the terminal without the server: same discount engine and tax calculator as the server,
/// local invoice numbers (terminal code + counter), and an outbox entry so the invoice uploads later.
/// </summary>
public sealed class LocalSalesService(CatalogCache catalog, Session session, TerminalConfig config)
{
    public CartPreview Preview(IReadOnlyList<CartItem> items, decimal manualDiscountPercent, string? coupon)
    {
        var cart = items.Select((item, i) => new CartLine(i, item.ProductId, catalog.Find(item.ProductId)?.CategoryId, item.Quantity, item.UnitPrice)).ToList();
        var discounts = DiscountEngine.Calculate(cart, catalog.Promotions, DateTimeOffset.Now, coupon);
        var priced = items.Select((item, i) => new PricedLine(i, item.Quantity, item.UnitPrice, catalog.Find(item.ProductId)?.TaxRate ?? 0m)).ToList();
        var totals = InvoiceCalculator.Calculate(priced, discounts, manualDiscountPercent, catalog.Settings.PricesIncludeTax,
            vatFromNet: catalog.Settings.ZatcaEnabled);
        return new CartPreview(totals, discounts);
    }

    /// <param name="beforeSave">Runs in the same local transaction, e.g. to mark a restaurant order paid.</param>
    public async Task<Invoice> CheckoutAsync(
        IReadOnlyList<CartItem> items, IReadOnlyList<PaymentInput> payments, decimal manualDiscountPercent, string? coupon,
        string? approvedBy, OrderContext order, Action<LocalDbContext, Invoice>? beforeSave = null)
    {
        if (items.Count == 0) throw new DomainException(ErrorCodes.EmptyCart);
        if (items.Any(i => i.Quantity <= 0)) throw new DomainException(ErrorCodes.InvalidQuantity);
        if (manualDiscountPercent is < 0 or > 100) throw new DomainException(ErrorCodes.InvalidDiscount);
        foreach (var item in items)
        {
            var product = catalog.Find(item.ProductId) ?? throw new DomainException(ErrorCodes.ProductNotFound, item.ProductId);
            if (!product.IsActive) throw new DomainException(ErrorCodes.ProductInactive, product.Name);
        }

        var preview = Preview(items, manualDiscountPercent, coupon);
        var totals = preview.Totals;

        if (payments.Any(p => p.Amount <= 0)) throw new DomainException(ErrorCodes.InvalidAmount);
        var paid = payments.Sum(p => p.Amount);
        if (paid < totals.Total) throw new DomainException(ErrorCodes.PaymentInsufficient, totals.Total, paid);
        if (payments.Where(p => p.Method != PaymentMethod.Cash).Sum(p => p.Amount) > totals.Total)
            throw new DomainException(ErrorCodes.NonCashOverpayment);

        await using var db = LocalDbContext.Create();
        var shift = await LocalShiftService.FindOpenAsync(db, session.UserId, config.TerminalCode)
                    ?? throw new DomainException(ErrorCodes.ShiftNotOpen);

        await using var tx = await db.Database.BeginTransactionAsync();
        var number = await db.NextAsync("invoice");

        var invoice = new Invoice
        {
            Number = $"{config.TerminalCode}-{number:D6}",
            TerminalCode = config.TerminalCode,
            ShiftId = shift.Id,
            CashierId = session.UserId,
            CashierName = session.UserName,
            IssuedAt = DateTimeOffset.UtcNow,
            OrderType = order.Type,
            RestaurantOrderId = order.RestaurantOrderId,
            TableNumber = order.TableNumber,
            OrderNumber = order.OrderNumber,
            CustomerName = order.CustomerName,
            CustomerPhone = order.CustomerPhone,
            Subtotal = totals.Subtotal,
            DiscountTotal = totals.DiscountTotal,
            TaxTotal = totals.TaxTotal,
            Total = totals.Total,
            Paid = paid,
            Change = paid - totals.Total,
            ManualDiscountPercent = manualDiscountPercent,
            ApprovedBy = approvedBy,
            AppliedPromotions = [.. preview.Discounts.AppliedPromotions],
        };

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var product = catalog.Find(item.ProductId)!;
            var calc = totals.Lines[i];
            invoice.Lines.Add(new InvoiceLine
            {
                InvoiceId = invoice.Id,
                ProductId = product.Id,
                ProductName = product.DisplayName(Localization.Loc.Instance.Culture),
                Barcode = item.Barcode,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                UnitCost = product.Cost,
                Discount = calc.Discount,
                TaxRate = product.TaxRate,
                TaxAmount = calc.TaxAmount,
                LineTotal = calc.NetTotal,
                Note = item.Note,
            });
        }
        foreach (var p in payments)
            invoice.Payments.Add(new Payment { InvoiceId = invoice.Id, Method = p.Method, Amount = p.Amount });

        db.Invoices.Add(invoice);
        if (catalog.Settings.ZatcaEnabled)
            await ZatcaTerminal.IssueAsync(db, invoice, catalog.Settings.EInvoicing!, id => catalog.Find(id)?.Unit ?? "pcs");
        db.Enqueue(OutboxItem.InvoiceKind, invoice.Id);
        beforeSave?.Invoke(db, invoice);

        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return invoice;
    }

    public async Task<IReadOnlyList<(Invoice Invoice, OutboxItem? Sync)>> RecentAsync(int take = 200)
    {
        await using var db = LocalDbContext.Create();
        var invoices = await db.Invoices.AsNoTracking().Include(i => i.Lines).Include(i => i.Payments)
            .OrderByDescending(i => i.IssuedAt).Take(take).ToListAsync();
        var ids = invoices.Select(i => i.Id).ToList();
        var outbox = await db.Outbox.AsNoTracking().Where(o => o.Kind == OutboxItem.InvoiceKind && ids.Contains(o.EntityId)).ToListAsync();
        return invoices.Select(i => (i, outbox.FirstOrDefault(o => o.EntityId == i.Id))).ToList();
    }
}

public sealed class LocalShiftService(Session session, TerminalConfig config)
{
    public static Task<Shift?> FindOpenAsync(LocalDbContext db, Guid userId, string terminal) =>
        db.Shifts.FirstOrDefaultAsync(s => s.UserId == userId && s.TerminalCode == terminal && s.ClosedAt == null);

    public async Task<ShiftReportDto?> CurrentAsync()
    {
        await using var db = LocalDbContext.Create();
        var shift = await FindOpenAsync(db, session.UserId, config.TerminalCode);
        return shift is null ? null : await BuildAsync(db, shift);
    }

    public async Task<ShiftReportDto> OpenAsync(decimal openingCash)
    {
        if (openingCash < 0) throw new DomainException(ErrorCodes.InvalidAmount);
        await using var db = LocalDbContext.Create();
        if (await FindOpenAsync(db, session.UserId, config.TerminalCode) is not null)
            throw new DomainException(ErrorCodes.ShiftAlreadyOpen);

        var shift = new Shift
        {
            UserId = session.UserId,
            UserName = session.UserName,
            TerminalCode = config.TerminalCode,
            OpenedAt = DateTimeOffset.UtcNow,
            OpeningCash = openingCash,
        };
        db.Shifts.Add(shift);
        db.Enqueue(OutboxItem.ShiftKind, shift.Id);
        await db.SaveChangesAsync();
        return await BuildAsync(db, shift);
    }

    public async Task<ShiftReportDto> CloseAsync(decimal countedCash)
    {
        if (countedCash < 0) throw new DomainException(ErrorCodes.InvalidAmount);
        await using var db = LocalDbContext.Create();
        var shift = await FindOpenAsync(db, session.UserId, config.TerminalCode) ?? throw new DomainException(ErrorCodes.ShiftNotOpen);

        var report = await BuildAsync(db, shift);
        shift.ClosedAt = DateTimeOffset.UtcNow;
        shift.ExpectedCash = report.ExpectedCash;
        shift.CountedCash = countedCash;
        shift.Difference = countedCash - report.ExpectedCash;
        db.Enqueue(OutboxItem.ShiftKind, shift.Id);
        await db.SaveChangesAsync();
        return await BuildAsync(db, shift);
    }

    /// <summary>Same figures as the server's X/Z report, from the invoices stored on this terminal.</summary>
    private static async Task<ShiftReportDto> BuildAsync(LocalDbContext db, Shift shift)
    {
        var invoices = await db.Invoices.AsNoTracking().Include(i => i.Payments).Where(i => i.ShiftId == shift.Id).ToListAsync();
        var sales = invoices.Where(i => !i.IsReturn).ToList();
        var returns = invoices.Where(i => i.IsReturn).ToList();
        var byMethod = invoices.SelectMany(i => i.Payments).GroupBy(p => p.Method).ToDictionary(g => g.Key, g => g.Sum(p => p.Amount));
        var cashNet = byMethod.GetValueOrDefault(PaymentMethod.Cash) - sales.Sum(i => i.Change);
        if (byMethod.ContainsKey(PaymentMethod.Cash)) byMethod[PaymentMethod.Cash] = cashNet;

        return new ShiftReportDto(
            shift.Id, shift.UserName, shift.TerminalCode, shift.OpenedAt, shift.ClosedAt, shift.OpeningCash,
            sales.Count, returns.Count, sales.Sum(i => i.Subtotal), sales.Sum(i => i.DiscountTotal), invoices.Sum(i => i.TaxTotal),
            invoices.Sum(i => i.Total), -returns.Sum(i => i.Total), byMethod, shift.OpeningCash + cashNet, shift.CountedCash, shift.Difference);
    }
}

/// <summary>
/// Dine-in and takeaway orders kept on this till (same domain rules as the server). Kitchen tickets go to the kitchen printer;
/// when an order is paid it becomes a normal invoice that syncs to the server.
/// </summary>
public sealed class LocalRestaurantService(CatalogCache catalog, Session session, LocalSalesService sales)
{
    public async Task<IReadOnlyList<DiningTable>> TablesAsync()
    {
        await using var db = LocalDbContext.Create();
        return (await db.DiningTables.AsNoTracking().ToListAsync())
            .OrderBy(t => t.Number.Length).ThenBy(t => t.Number, StringComparer.CurrentCulture).ToList();
    }

    public async Task<IReadOnlyList<RestaurantOrder>> OpenOrdersAsync()
    {
        await using var db = LocalDbContext.Create();
        return await db.RestaurantOrders.AsNoTracking().Include(o => o.Lines)
            .Where(o => o.Status != RestaurantOrderStatus.Completed && o.Status != RestaurantOrderStatus.Cancelled)
            .OrderBy(o => o.CreatedAt)
            .ToListAsync();
    }

    public async Task<RestaurantOrder> GetAsync(Guid id)
    {
        await using var db = LocalDbContext.Create();
        return await db.RestaurantOrders.AsNoTracking().Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id)
               ?? throw new DomainException(ErrorCodes.NotFound, id);
    }

    public async Task<RestaurantOrder> CreateAsync(OrderType type, Guid? tableId, string? customerName, string? customerPhone, IReadOnlyList<CartItem> items)
    {
        if (type == OrderType.Retail) throw new DomainException(ErrorCodes.InvalidOrderState);
        await using var db = LocalDbContext.Create();

        var today = DateOnly.FromDateTime(DateTime.Now);
        var todays = await db.RestaurantOrders.Where(o => o.BusinessDate == today).Select(o => o.OrderNumber).ToListAsync();

        var order = new RestaurantOrder
        {
            OrderNumber = todays.Count == 0 ? 1 : todays.Max() + 1,
            BusinessDate = today,
            Type = type,
            CustomerName = customerName,
            CustomerPhone = customerPhone,
            CreatedById = session.UserId,
        };

        if (type == OrderType.DineIn)
        {
            var table = await FreeTableAsync(db, tableId, null);
            order.TableId = table.Id;
            order.TableNumber = table.Number;
            table.Status = TableStatus.Occupied;
        }

        foreach (var item in items) order.AddLine(ToLine(item));
        db.RestaurantOrders.Add(order);
        await db.SaveChangesAsync();
        return order;
    }

    public async Task<RestaurantOrder> AddItemsAsync(Guid orderId, IReadOnlyList<CartItem> items)
    {
        await using var db = LocalDbContext.Create();
        var order = await LoadAsync(db, orderId);
        foreach (var item in items)
        {
            var line = ToLine(item);
            order.AddLine(line);
            db.RestaurantOrderLines.Add(line);
        }
        await db.SaveChangesAsync();
        return order;
    }

    /// <summary>Removes a line that has not gone to the kitchen yet.</summary>
    public async Task RemoveLineAsync(Guid orderId, Guid lineId)
    {
        await using var db = LocalDbContext.Create();
        var order = await LoadAsync(db, orderId);
        var line = order.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new DomainException(ErrorCodes.NotFound, lineId);
        if (line.SentToKitchen || order.IsPaid) throw new DomainException(ErrorCodes.InvalidOrderState);
        db.RestaurantOrderLines.Remove(line);
        await db.SaveChangesAsync();
    }

    public async Task<KitchenTicketDto> SendToKitchenAsync(Guid orderId)
    {
        await using var db = LocalDbContext.Create();
        var order = await LoadAsync(db, orderId);
        var sent = order.SendToKitchen(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
        return new KitchenTicketDto(order.Id, KitchenLabel(order), order.Type, order.SentToKitchenAt,
            sent.Select(l => new KitchenTicketLineDto(l.ProductName, l.Quantity, l.Modifiers, l.Note, l.Round)).ToList());
    }

    public async Task<RestaurantOrder> SwitchTypeAsync(Guid orderId, OrderType type, Guid? tableId)
    {
        await using var db = LocalDbContext.Create();
        var order = await LoadAsync(db, orderId);
        var oldTableId = order.TableId;

        if (type == OrderType.DineIn)
        {
            var table = await FreeTableAsync(db, tableId, oldTableId);
            order.SwitchType(OrderType.DineIn, table.Id, table.Number);
            table.Status = TableStatus.Occupied;
        }
        else
        {
            order.SwitchType(type, null, null);
        }

        if (oldTableId is { } old && old != order.TableId) await SetTableAsync(db, old, TableStatus.Free);
        await db.SaveChangesAsync();
        return order;
    }

    public async Task<Invoice> PayAsync(Guid orderId, IReadOnlyList<PaymentInput> payments, decimal manualDiscountPercent, string? coupon, string? approvedBy)
    {
        RestaurantOrder snapshot;
        await using (var db = LocalDbContext.Create())
        {
            snapshot = await LoadAsync(db, orderId);
            snapshot.EnsureCanPay();
        }

        var items = snapshot.Lines
            .OrderBy(l => l.Round).ThenBy(l => l.CreatedAt)
            .Select(l => new CartItem(l.ProductId, l.Quantity, l.UnitPrice,
                string.Join(" · ", new[] { l.Modifiers, l.Note }.Where(s => !string.IsNullOrWhiteSpace(s)))))
            .ToList();

        var context = new OrderContext(snapshot.Type, snapshot.Id, snapshot.TableNumber, snapshot.OrderNumber, snapshot.CustomerName, snapshot.CustomerPhone);

        return await sales.CheckoutAsync(items, payments, manualDiscountPercent, coupon, approvedBy, context, (db, invoice) =>
        {
            var order = db.RestaurantOrders.Include(o => o.Lines).First(o => o.Id == orderId);
            order.MarkPaid(invoice.Id, DateTimeOffset.UtcNow);
            if (order.Type == OrderType.DineIn && order.TableId is { } tableId)
            {
                var table = db.DiningTables.FirstOrDefault(t => t.Id == tableId);
                if (table is not null) table.Status = TableStatus.Free;
            }
        });
    }

    public Task MarkReadyAsync(Guid orderId) => UpdateAsync(orderId, o => o.MarkReady(DateTimeOffset.UtcNow));

    public Task MarkServedAsync(Guid orderId) => UpdateAsync(orderId, o => o.MarkServed());

    public async Task CancelAsync(Guid orderId)
    {
        await using var db = LocalDbContext.Create();
        var order = await LoadAsync(db, orderId);
        order.Cancel();
        if (order.TableId is { } tableId) await SetTableAsync(db, tableId, TableStatus.Free);
        await db.SaveChangesAsync();
    }

    public static string KitchenLabel(RestaurantOrder order) =>
        order.Type == OrderType.DineIn
            ? Localization.Loc.F("Sales.TableLabel", order.TableNumber ?? "")
            : Localization.Loc.F("Sales.OrderLabel", order.OrderNumber);

    private async Task UpdateAsync(Guid orderId, Action<RestaurantOrder> change)
    {
        await using var db = LocalDbContext.Create();
        var order = await LoadAsync(db, orderId);
        change(order);
        await db.SaveChangesAsync();
    }

    private RestaurantOrderLine ToLine(CartItem item)
    {
        var product = catalog.Find(item.ProductId) ?? throw new DomainException(ErrorCodes.ProductNotFound, item.ProductId);
        return new RestaurantOrderLine
        {
            ProductId = product.Id,
            ProductName = product.DisplayName(Localization.Loc.Instance.Culture),
            Quantity = item.Quantity,
            UnitPrice = item.UnitPrice,
            Modifiers = item.Note,
        };
    }

    private static async Task<RestaurantOrder> LoadAsync(LocalDbContext db, Guid id) =>
        await db.RestaurantOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id)
        ?? throw new DomainException(ErrorCodes.NotFound, id);

    private static async Task<DiningTable> FreeTableAsync(LocalDbContext db, Guid? tableId, Guid? currentTableId)
    {
        if (tableId is null) throw new DomainException(ErrorCodes.TableRequired);
        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId) ?? throw new DomainException(ErrorCodes.NotFound, tableId);
        if (table.Status != TableStatus.Free && table.Id != currentTableId) throw new DomainException(ErrorCodes.TableNotAvailable, table.Number);
        return table;
    }

    private static async Task SetTableAsync(LocalDbContext db, Guid tableId, TableStatus status)
    {
        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId);
        if (table is not null) table.Status = status;
    }
}
