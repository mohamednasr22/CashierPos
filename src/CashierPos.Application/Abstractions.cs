using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Inventory;
using CashierPos.Domain.Promotions;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace CashierPos.Application.Abstractions;

public interface IPosDbContext
{
    DbSet<StoreSettings> StoreSettings { get; }
    DbSet<Category> Categories { get; }
    DbSet<Product> Products { get; }
    DbSet<ProductBarcode> ProductBarcodes { get; }
    DbSet<RecipeItem> RecipeItems { get; }
    DbSet<Warehouse> Warehouses { get; }
    DbSet<StockLevel> StockLevels { get; }
    DbSet<StockMovement> StockMovements { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<InvoiceLine> InvoiceLines { get; }
    DbSet<Payment> Payments { get; }
    DbSet<Shift> Shifts { get; }
    DbSet<Promotion> Promotions { get; }
    DbSet<DiningTable> DiningTables { get; }
    DbSet<RestaurantOrder> RestaurantOrders { get; }
    DbSet<RestaurantOrderLine> RestaurantOrderLines { get; }
    DbSet<Role> Roles { get; }
    DbSet<AppUser> Users { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<CashierPos.Domain.EInvoicing.EInvoiceDocument> EInvoiceDocuments { get; }

    DatabaseFacade Database { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>The signed-in user and the terminal (till) the request comes from.</summary>
public interface ICurrentUser
{
    Guid UserId { get; }
    string UserName { get; }
    string TerminalCode { get; }
    /// <summary>Two-letter UI language of the request, e.g. "ar" or "en".</summary>
    string Culture { get; }
    bool HasPermission(string permission);
}

public interface IPasswordHashing
{
    string Hash(string value);
    bool Verify(string hash, string value);
}

public interface IInvoiceNumberGenerator
{
    /// <summary>Returns the next number for the terminal, e.g. "T01-000154". Must run inside the sale's transaction.</summary>
    Task<string> NextAsync(string terminalCode, CancellationToken ct);
}

public static class PosDbContextExtensions
{
    public static async Task<StoreSettings> GetSettingsAsync(this IPosDbContext db, CancellationToken ct) =>
        await db.StoreSettings.OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(ct)
        ?? throw new DomainException(ErrorCodes.NotFound, "settings");

    public static void AddAudit(this IPosDbContext db, ICurrentUser user, string action, string? entityName = null, object? entityId = null, string? details = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            UserId = user.UserId == Guid.Empty ? null : user.UserId,
            UserName = user.UserName,
            TerminalCode = user.TerminalCode,
            Action = action,
            EntityName = entityName,
            EntityId = entityId?.ToString(),
            Details = details,
        });
}
