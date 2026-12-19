using CashierPos.Api.Security;
using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Application.Inventory;
using CashierPos.Application.Reports;
using CashierPos.Application.Restaurant;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Inventory;
using CashierPos.Domain.Restaurant;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Api.Endpoints;

public sealed record SaveWarehouseRequest(string Name, bool IsDefault = false);

public sealed record SaveTableRequest(string Number, string? Area, int Seats = 4);

public sealed record ZatcaRegisteredRequest(string CommonName, string Environment, DateTimeOffset ValidUntil);

public static class OperationsEndpoints
{
    public static RouteGroupBuilder MapInventoryEndpoints(this RouteGroupBuilder api)
    {
        var inventory = api.MapGroup("/inventory").WithTags("Inventory");

        inventory.MapGet("/levels", async (bool? lowOnly, string? search, InventoryService service, CancellationToken ct) =>
            TypedResults.Ok(await service.LevelsAsync(lowOnly ?? false, search, ct)))
            .RequireAuthorization();

        inventory.MapGet("/movements/{productId:guid}", async (Guid productId, int? take, InventoryService service, CancellationToken ct) =>
            TypedResults.Ok(await service.MovementsAsync(productId, take ?? 100, ct)))
            .RequirePermission(Permissions.InventoryManage);

        inventory.MapPost("/adjust", async (StockAdjustmentRequest r, InventoryService service, CancellationToken ct) =>
        {
            await service.AdjustAsync(r, ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.InventoryManage);

        inventory.MapPost("/receive", async (GoodsReceiptRequest r, InventoryService service, CancellationToken ct) =>
        {
            await service.ReceiveAsync(r, ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.InventoryManage);

        var warehouses = api.MapGroup("/warehouses").WithTags("Inventory");

        warehouses.MapGet("/", async (IPosDbContext db, CancellationToken ct) =>
            TypedResults.Ok(await db.Warehouses.AsNoTracking().OrderByDescending(w => w.IsDefault).ThenBy(w => w.Name).ToListAsync(ct)))
            .RequireAuthorization();

        warehouses.MapPost("/", async (SaveWarehouseRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            if (r.IsDefault)
                await db.Warehouses.Where(w => w.IsDefault).ExecuteUpdateAsync(s => s.SetProperty(w => w.IsDefault, false), ct);
            var warehouse = new Warehouse { Name = r.Name.Trim(), IsDefault = r.IsDefault };
            db.Warehouses.Add(warehouse);
            db.AddAudit(me, "warehouse.create", nameof(Warehouse), warehouse.Id, $"{warehouse.Name}{(warehouse.IsDefault ? " (default)" : "")}");
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/warehouses/{warehouse.Id}", warehouse);
        }).RequirePermission(Permissions.InventoryManage);

        return api;
    }

    public static RouteGroupBuilder MapRestaurantEndpoints(this RouteGroupBuilder api)
    {
        var restaurant = api.MapGroup("/restaurant").WithTags("Restaurant");

        // ----- Tables -----
        restaurant.MapGet("/tables", async (IPosDbContext db, CancellationToken ct) =>
            TypedResults.Ok(await db.DiningTables.AsNoTracking().OrderBy(t => t.Area).ThenBy(t => t.Number).ToListAsync(ct)))
            .RequireAuthorization();

        restaurant.MapPost("/tables", async (SaveTableRequest r, IPosDbContext db, CancellationToken ct) =>
        {
            if (await db.DiningTables.AnyAsync(t => t.Number == r.Number, ct)) throw new DomainException(ErrorCodes.DuplicateName, r.Number);
            var table = new DiningTable { Number = r.Number.Trim(), Area = r.Area, Seats = r.Seats };
            db.DiningTables.Add(table);
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/restaurant/tables/{table.Id}", table);
        }).RequirePermission(Permissions.SettingsManage);

        // ----- Orders: dine-in and takeaway -----
        var orders = restaurant.MapGroup("/orders").RequirePermission(Permissions.RestaurantOrders);

        orders.MapGet("/", async (OrderType? type, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.OpenOrdersAsync(type, ct)));

        orders.MapGet("/{id:guid}", async (Guid id, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.GetAsync(id, ct)));

        orders.MapPost("/", async (CreateOrderRequest r, RestaurantOrderService service, CancellationToken ct) =>
        {
            var order = await service.CreateAsync(r, ct);
            return TypedResults.Created($"/api/restaurant/orders/{order.Id}", order);
        });

        orders.MapPost("/{id:guid}/items", async (Guid id, List<OrderLineRequest> lines, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.AddItemsAsync(id, lines, ct)));

        orders.MapPost("/{id:guid}/switch-type", async (Guid id, SwitchOrderTypeRequest r, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.SwitchTypeAsync(id, r, ct)));

        orders.MapPost("/{id:guid}/send-to-kitchen", async (Guid id, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.SendToKitchenAsync(id, ct)));

        orders.MapPost("/{id:guid}/served", async (Guid id, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.MarkServedAsync(id, ct)));

        orders.MapPost("/{id:guid}/pay", async (Guid id, PayOrderRequest r, RestaurantOrderService service, CancellationToken ct) =>
        {
            var invoice = await service.PayAsync(id, r, ct);
            return TypedResults.Created($"/api/invoices/{invoice.Id}", invoice);
        }).RequirePermission(Permissions.SalesCheckout);

        orders.MapPost("/{id:guid}/cancel", async (Guid id, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.CancelAsync(id, ct)))
            .RequirePermission(Permissions.RestaurantCancel);

        // ----- Kitchen screen -----
        var kitchen = restaurant.MapGroup("/kitchen").RequirePermission(Permissions.RestaurantKitchen);

        kitchen.MapGet("/", async (RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.KitchenQueueAsync(ct)));

        kitchen.MapPost("/{id:guid}/ready", async (Guid id, RestaurantOrderService service, CancellationToken ct) =>
            TypedResults.Ok(await service.MarkReadyAsync(id, ct)));

        return api;
    }

    public static RouteGroupBuilder MapAuditEndpoints(this RouteGroupBuilder api)
    {
        var audit = api.MapGroup("/audit").WithTags("Audit").RequireAuthorization();

        audit.MapPost("/zatca-registered", async (ZatcaRegisteredRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            db.AddAudit(me, "zatca.register", "EInvoicing", r.CommonName,
                $"env {r.Environment}, valid until {r.ValidUntil:yyyy-MM-dd}");
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.SettingsManage);

        audit.MapGet("/verify", async (IPosDbContext db, CancellationToken ct) =>
        {
            var result = await AuditChain.VerifyAsync(db, ct);
            return TypedResults.Ok(result);
        }).RequirePermission(Permissions.UsersManage);

        return api;
    }

    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder api)
    {
        var reports = api.MapGroup("/reports").WithTags("Reports").RequirePermission(Permissions.ReportsView);

        // groupBy = daily | weekly | monthly
        reports.MapGet("/sales", async (DateOnly? from, DateOnly? to, string? groupBy, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(await service.SalesAsync(from, to, groupBy, ct)));

        reports.MapGet("/top-products", async (DateOnly? from, DateOnly? to, int? take, ReportService service, CancellationToken ct) =>
            TypedResults.Ok(await service.TopProductsAsync(from, to, take ?? 20, ct)));

        reports.MapGet("/low-stock", async (InventoryService service, CancellationToken ct) =>
            TypedResults.Ok(await service.LevelsAsync(lowOnly: true, search: null, ct)));

        reports.MapGet("/audit", async (DateOnly? from, DateOnly? to, string? action, Guid? userId,
            string? entity, string? search, int? skip, int? take, IPosDbContext db, CancellationToken ct) =>
        {
            var query = db.AuditLogs.AsNoTracking();
            if (from is { } f)
                query = query.Where(a => a.CreatedAt >= new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
            if (to is { } t)
                query = query.Where(a => a.CreatedAt < new DateTimeOffset(t.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
            if (!string.IsNullOrWhiteSpace(action)) query = query.Where(a => a.Action == action);
            if (userId is { } uid) query = query.Where(a => a.UserId == uid);
            if (!string.IsNullOrWhiteSpace(entity)) query = query.Where(a => a.EntityName == entity);
            if (!string.IsNullOrWhiteSpace(search))
                query = query.Where(a => a.UserName.Contains(search) || (a.Details ?? "").Contains(search));

            var total = await query.CountAsync(ct);
            var rows = await query.OrderByDescending(a => a.CreatedAt)
                .Skip(Math.Max(0, skip ?? 0))
                .Take(Math.Clamp(take ?? 200, 1, 1000))
                .ToListAsync(ct);
            return TypedResults.Ok(new { total, rows });
        }).RequirePermission(Permissions.UsersManage);

        return api;
    }
}
