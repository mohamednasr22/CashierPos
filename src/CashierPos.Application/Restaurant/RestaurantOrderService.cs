using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Application.Sales;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Application.Restaurant;

/// <summary>Dine-in and takeaway orders, the kitchen queue and table status.</summary>
public sealed class RestaurantOrderService(IPosDbContext db, ICurrentUser user, CheckoutService checkout, TimeProvider clock)
{
    public async Task<RestaurantOrderDto> CreateAsync(CreateOrderRequest request, CancellationToken ct)
    {
        if (request.Type == OrderType.Retail) throw new DomainException(ErrorCodes.InvalidOrderState);

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var lastNumber = await db.RestaurantOrders.Where(o => o.BusinessDate == today).MaxAsync(o => (int?)o.OrderNumber, ct) ?? 0;

        var order = new RestaurantOrder
        {
            OrderNumber = lastNumber + 1,
            BusinessDate = today,
            Type = request.Type,
            CustomerName = request.CustomerName,
            CustomerPhone = request.CustomerPhone,
            CreatedById = user.UserId,
        };

        if (request.Type == OrderType.DineIn)
        {
            var table = await GetAvailableTableAsync(request.TableId, currentOrderTableId: null, ct);
            order.TableId = table.Id;
            order.TableNumber = table.Number;
            table.Status = TableStatus.Occupied;
        }

        foreach (var line in request.Lines ?? [])
            order.AddLine(await BuildLineAsync(line, ct));

        db.RestaurantOrders.Add(order);
        await db.SaveChangesAsync(ct);
        return order.ToDto();
    }

    public async Task<RestaurantOrderDto> AddItemsAsync(Guid orderId, List<OrderLineRequest> lines, CancellationToken ct)
    {
        if (lines is not { Count: > 0 }) throw new DomainException(ErrorCodes.EmptyCart);
        var order = await LoadAsync(orderId, ct);
        foreach (var line in lines)
        {
            var newLine = await BuildLineAsync(line, ct);
            order.AddLine(newLine);
            db.RestaurantOrderLines.Add(newLine);
        }
        await db.SaveChangesAsync(ct);
        return order.ToDto();
    }

    /// <summary>Dine-in ⇄ takeaway, allowed until the order is paid. Frees or occupies tables as needed.</summary>
    public async Task<RestaurantOrderDto> SwitchTypeAsync(Guid orderId, SwitchOrderTypeRequest request, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        var oldTableId = order.TableId;

        if (request.Type == OrderType.DineIn)
        {
            var table = await GetAvailableTableAsync(request.TableId, oldTableId, ct);
            order.SwitchType(OrderType.DineIn, table.Id, table.Number);
            table.Status = TableStatus.Occupied;
        }
        else
        {
            order.SwitchType(request.Type, null, null);
        }

        if (oldTableId is not null && oldTableId != order.TableId)
            await FreeTableAsync(oldTableId.Value, ct);

        await db.SaveChangesAsync(ct);
        return order.ToDto();
    }

    public async Task<KitchenTicketDto> SendToKitchenAsync(Guid orderId, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        var sent = order.SendToKitchen(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return ToTicket(order, sent);
    }

    public async Task<RestaurantOrderDto> MarkReadyAsync(Guid orderId, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        order.MarkReady(clock.GetUtcNow());
        await db.SaveChangesAsync(ct);
        return order.ToDto();
    }

    public async Task<RestaurantOrderDto> MarkServedAsync(Guid orderId, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        order.MarkServed();
        await db.SaveChangesAsync(ct);
        return order.ToDto();
    }

    /// <summary>
    /// Dine-in: pays the whole bill at the end (several payments = split bill) and frees the table.
    /// Takeaway: pays upfront; the order can then go to the kitchen.
    /// </summary>
    public async Task<InvoiceDto> PayAsync(Guid orderId, PayOrderRequest request, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        order.EnsureCanPay();

        var productIds = order.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var lines = order.Lines
            .Select(l => new CheckoutService.DraftLine(
                products[l.ProductId], l.Quantity, l.UnitPrice, Barcode: null,
                Note: string.Join(" · ", new[] { l.Modifiers, l.Note }.Where(s => !string.IsNullOrWhiteSpace(s))),
                SerialNumber: null))
            .ToList();

        var draft = new CheckoutService.InvoiceDraft(
            order.Type, lines, request.Payments, request.ManualDiscountPercent, request.CouponCode, request.ManagerPin,
            order.CustomerName, order.CustomerPhone, order.Id, order.TableNumber, order.OrderNumber);

        var tableToFree = order.Type == OrderType.DineIn ? order.TableId : null;
        if (tableToFree is { } tableId)
        {
            var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct);
            if (table is not null) table.Status = TableStatus.Free;
        }

        return await checkout.CreateInvoiceAsync(draft, invoice => order.MarkPaid(invoice.Id, clock.GetUtcNow()), ct);
    }

    public async Task<RestaurantOrderDto> CancelAsync(Guid orderId, CancellationToken ct)
    {
        var order = await LoadAsync(orderId, ct);
        order.Cancel();
        if (order.TableId is { } tableId) await FreeTableAsync(tableId, ct);
        db.AddAudit(user, "restaurant.cancel", nameof(RestaurantOrder), order.Id, order.KitchenLabel);
        await db.SaveChangesAsync(ct);
        return order.ToDto();
    }

    public async Task<RestaurantOrderDto> GetAsync(Guid orderId, CancellationToken ct) => (await LoadAsync(orderId, ct)).ToDto();

    public async Task<IReadOnlyList<RestaurantOrderDto>> OpenOrdersAsync(OrderType? type, CancellationToken ct)
    {
        var query = db.RestaurantOrders.AsNoTracking().Include(o => o.Lines)
            .Where(o => o.Status != RestaurantOrderStatus.Completed && o.Status != RestaurantOrderStatus.Cancelled);
        if (type is not null) query = query.Where(o => o.Type == type);
        var orders = await query.OrderBy(o => o.CreatedAt).ToListAsync(ct);
        return orders.Select(o => o.ToDto()).ToList();
    }

    /// <summary>What the kitchen screen shows: one queue for dine-in and takeaway, oldest first.</summary>
    public async Task<IReadOnlyList<KitchenTicketDto>> KitchenQueueAsync(CancellationToken ct)
    {
        var orders = await db.RestaurantOrders.AsNoTracking().Include(o => o.Lines)
            .Where(o => o.Status == RestaurantOrderStatus.InKitchen)
            .OrderBy(o => o.SentToKitchenAt)
            .ToListAsync(ct);
        return orders.Select(o =>
        {
            var lastRound = o.Lines.Where(l => l.SentToKitchen).Select(l => l.Round).DefaultIfEmpty(1).Max();
            return ToTicket(o, o.Lines.Where(l => l.SentToKitchen && l.Round == lastRound).ToList());
        }).ToList();
    }

    private static KitchenTicketDto ToTicket(RestaurantOrder order, IEnumerable<RestaurantOrderLine> lines) => new(
        order.Id, order.KitchenLabel, order.Type, order.SentToKitchenAt,
        lines.Select(l => new KitchenTicketLineDto(l.ProductName, l.Quantity, l.Modifiers, l.Note, l.Round)).ToList());

    private async Task<RestaurantOrder> LoadAsync(Guid id, CancellationToken ct) =>
        await db.RestaurantOrders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct)
        ?? throw new DomainException(ErrorCodes.NotFound, id);

    private async Task<RestaurantOrderLine> BuildLineAsync(OrderLineRequest line, CancellationToken ct)
    {
        if (line.ModifiersPrice < 0) throw new DomainException(ErrorCodes.InvalidAmount);
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == line.ProductId, ct)
                      ?? throw new DomainException(ErrorCodes.ProductNotFound, line.ProductId);
        if (!product.IsActive) throw new DomainException(ErrorCodes.ProductInactive, product.Name);

        return new RestaurantOrderLine
        {
            ProductId = product.Id,
            ProductName = product.DisplayName(user.Culture),
            Quantity = line.Quantity,
            UnitPrice = product.Price + line.ModifiersPrice,
            Modifiers = line.Modifiers,
            Note = line.Note,
        };
    }

    private async Task<DiningTable> GetAvailableTableAsync(Guid? tableId, Guid? currentOrderTableId, CancellationToken ct)
    {
        if (tableId is null) throw new DomainException(ErrorCodes.TableRequired);
        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct)
                    ?? throw new DomainException(ErrorCodes.NotFound, tableId);
        if (table.Status != TableStatus.Free && table.Id != currentOrderTableId)
            throw new DomainException(ErrorCodes.TableNotAvailable, table.Number);
        return table;
    }

    private async Task FreeTableAsync(Guid tableId, CancellationToken ct)
    {
        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId, ct);
        if (table is not null) table.Status = TableStatus.Free;
    }
}
