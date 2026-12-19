using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Application.Inventory;

/// <summary>Every stock change goes through here: it records a movement and updates the cached level.</summary>
public static class StockLedger
{
    public static async Task<Warehouse> DefaultWarehouseAsync(IPosDbContext db, CancellationToken ct) =>
        await db.Warehouses.OrderByDescending(w => w.IsDefault).ThenBy(w => w.CreatedAt).FirstOrDefaultAsync(ct)
        ?? throw new DomainException(ErrorCodes.NotFound, "warehouse");

    public static async Task ApplyAsync(
        IPosDbContext db, Guid productId, Guid warehouseId, decimal quantity, StockMovementType type,
        string? reference, Guid? userId, bool allowNegative, string? productName = null, string? reason = null,
        string? batchNo = null, DateOnly? expiryDate = null, string? serialNumber = null, CancellationToken ct = default)
    {
        // Check the change tracker first: the same product can appear twice in one sale.
        var level = db.StockLevels.Local.FirstOrDefault(s => s.ProductId == productId && s.WarehouseId == warehouseId)
                    ?? await db.StockLevels.FirstOrDefaultAsync(s => s.ProductId == productId && s.WarehouseId == warehouseId, ct);
        if (level is null)
        {
            level = new StockLevel { ProductId = productId, WarehouseId = warehouseId };
            db.StockLevels.Add(level);
        }

        if (!allowNegative && quantity < 0 && level.Quantity + quantity < 0)
            throw new DomainException(ErrorCodes.InsufficientStock, productName ?? productId.ToString());

        level.Quantity += quantity;
        AddMovement(db, productId, warehouseId, quantity, type, reference, userId, reason, batchNo, expiryDate, serialNumber);
    }

    /// <summary>
    /// Stock out for one sold line. Restaurant menu items with a recipe consume their ingredients instead of themselves;
    /// products that do not track stock are skipped.
    /// </summary>
    public static async Task DeductForSaleAsync(
        IPosDbContext db, Product product, decimal quantity, Guid warehouseId, string reference, Guid? userId,
        bool allowNegative, string? serialNumber, CancellationToken ct)
    {
        var recipe = await db.RecipeItems.Where(r => r.ProductId == product.Id).ToListAsync(ct);
        if (recipe.Count > 0)
        {
            foreach (var item in recipe)
                await ApplyAsync(db, item.IngredientId, warehouseId, -item.Quantity * quantity,
                    StockMovementType.RecipeConsumption, reference, userId, allowNegative: true, ct: ct);
            return;
        }

        if (!product.TrackStock) return;
        await ApplyAsync(db, product.Id, warehouseId, -quantity, StockMovementType.Sale,
            reference, userId, allowNegative, product.Name, serialNumber: serialNumber, ct: ct);
    }

    private static void AddMovement(
        IPosDbContext db, Guid productId, Guid warehouseId, decimal quantity, StockMovementType type, string? reference,
        Guid? userId, string? reason, string? batchNo, DateOnly? expiryDate, string? serialNumber)
    {
        db.StockMovements.Add(new StockMovement
        {
            ProductId = productId,
            WarehouseId = warehouseId,
            Quantity = quantity,
            Type = type,
            Reference = reference,
            Reason = reason,
            UserId = userId,
            BatchNo = batchNo,
            ExpiryDate = expiryDate,
            SerialNumber = serialNumber,
        });
    }
}

public sealed class InventoryService(IPosDbContext db, ICurrentUser user)
{
    public async Task AdjustAsync(StockAdjustmentRequest request, CancellationToken ct)
    {
        if (request.Quantity == 0) throw new DomainException(ErrorCodes.InvalidQuantity);
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == request.ProductId, ct)
                      ?? throw new DomainException(ErrorCodes.ProductNotFound, request.ProductId);
        var warehouseId = request.WarehouseId ?? (await StockLedger.DefaultWarehouseAsync(db, ct)).Id;

        await StockLedger.ApplyAsync(db, product.Id, warehouseId, request.Quantity, StockMovementType.Adjustment,
            reference: null, user.UserId, allowNegative: true, product.Name, request.Reason, ct: ct);
        db.AddAudit(user, "inventory.adjust", "Product", product.Id, $"{request.Quantity:+0.###;-0.###} ({request.Reason})");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Goods received from a supplier. Updates the weighted average cost.</summary>
    public async Task ReceiveAsync(GoodsReceiptRequest request, CancellationToken ct)
    {
        if (request.Quantity <= 0) throw new DomainException(ErrorCodes.InvalidQuantity);
        if (request.UnitCost < 0) throw new DomainException(ErrorCodes.InvalidAmount);
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == request.ProductId, ct)
                      ?? throw new DomainException(ErrorCodes.ProductNotFound, request.ProductId);
        var warehouseId = request.WarehouseId ?? (await StockLedger.DefaultWarehouseAsync(db, ct)).Id;

        var onHand = await db.StockLevels.Where(s => s.ProductId == product.Id).SumAsync(s => s.Quantity, ct);
        product.Cost = onHand <= 0
            ? request.UnitCost
            : Math.Round((onHand * product.Cost + request.Quantity * request.UnitCost) / (onHand + request.Quantity), 4);

        await StockLedger.ApplyAsync(db, product.Id, warehouseId, request.Quantity, StockMovementType.Purchase,
            request.Reference, user.UserId, allowNegative: true, product.Name,
            batchNo: request.BatchNo, expiryDate: request.ExpiryDate, ct: ct);
        var batchNote = string.IsNullOrWhiteSpace(request.BatchNo) ? "" : $" batch {request.BatchNo}";
        var refNote = string.IsNullOrWhiteSpace(request.Reference) ? "" : $" ref {request.Reference}";
        db.AddAudit(user, "inventory.receive", "Product", product.Id,
            $"+{request.Quantity:0.###} @ {request.UnitCost:0.##}{batchNote}{refNote}");
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<StockLevelDto>> LevelsAsync(bool lowOnly, string? search, CancellationToken ct)
    {
        var query =
            from s in db.StockLevels
            join p in db.Products on s.ProductId equals p.Id
            join w in db.Warehouses on s.WarehouseId equals w.Id
            where p.TrackStock
            select new { s.ProductId, p.Name, p.Sku, s.WarehouseId, WarehouseName = w.Name, s.Quantity, p.ReorderLevel };

        if (lowOnly) query = query.Where(x => x.Quantity <= x.ReorderLevel);
        if (!string.IsNullOrWhiteSpace(search)) query = query.Where(x => x.Name.Contains(search) || x.Sku.Contains(search));

        var rows = await query.OrderBy(x => x.Name).Take(1000).ToListAsync(ct);
        return rows.Select(x => new StockLevelDto(x.ProductId, x.Name, x.Sku, x.WarehouseId, x.WarehouseName,
            x.Quantity, x.ReorderLevel, x.Quantity <= x.ReorderLevel)).ToList();
    }

    public async Task<IReadOnlyList<StockMovementDto>> MovementsAsync(Guid productId, int take, CancellationToken ct) =>
        await db.StockMovements
            .Where(m => m.ProductId == productId)
            .OrderByDescending(m => m.CreatedAt)
            .Take(Math.Clamp(take, 1, 500))
            .Select(m => new StockMovementDto(m.Id, m.CreatedAt, m.Type, m.Quantity, m.Reference, m.Reason, m.BatchNo, m.ExpiryDate, m.SerialNumber))
            .ToListAsync(ct);
}
