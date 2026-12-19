using System.Security.Cryptography;
using System.Text;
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
    /// <summary>Remote IP of the caller, if known. Empty for in-process callers.</summary>
    string? IpAddress => null;
    /// <summary>User-Agent header of the caller, if known.</summary>
    string? UserAgent => null;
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

    public static void AddAudit(this IPosDbContext db, ICurrentUser user, string action, string? entityName = null, object? entityId = null, string? details = null)
    {
        var entry = new AuditLog
        {
            UserId = user.UserId == Guid.Empty ? null : user.UserId,
            UserName = user.UserName,
            TerminalCode = user.TerminalCode,
            Action = action,
            EntityName = entityName,
            EntityId = entityId?.ToString(),
            Details = details,
            IpAddress = user.IpAddress,
            UserAgent = user.UserAgent,
        };
        AuditChain.Seal(db, entry);
        db.AuditLogs.Add(entry);
    }

    /// <summary>Audit for callers with no signed-in user (login attempts, anonymous events).</summary>
    public static void AddAnonymousAudit(this IPosDbContext db, string userName, string terminalCode, string action,
        string? entityName = null, object? entityId = null, string? details = null,
        string? ipAddress = null, string? userAgent = null)
    {
        var entry = new AuditLog
        {
            UserId = null,
            UserName = userName,
            TerminalCode = terminalCode,
            Action = action,
            EntityName = entityName,
            EntityId = entityId?.ToString(),
            Details = details,
            IpAddress = ipAddress,
            UserAgent = userAgent,
        };
        AuditChain.Seal(db, entry);
        db.AuditLogs.Add(entry);
    }
}

/// <summary>
/// Append-only hash chain for audit logs. Each row stores the hash of the previous row
/// and a hash of its own fields (including PreviousHash), so tampering or deletion breaks the chain.
/// </summary>
public static class AuditChain
{
    private const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>Sets PreviousHash and Hash on the entry before it is added to the DbSet.</summary>
    public static void Seal(IPosDbContext db, AuditLog entry)
    {
        var last = db.AuditLogs.Local.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefault();
        entry.PreviousHash = last?.Hash ?? db.AuditLogs.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Select(a => a.Hash).FirstOrDefault() ?? GenesisHash;
        entry.Hash = ComputeHash(entry);
    }

    /// <summary>Deterministic SHA-256 of the row's immutable fields.</summary>
    public static string ComputeHash(AuditLog e)
    {
        var payload = string.Join("|",
            e.Id, e.CreatedAt.ToString("O"), e.UserId, e.UserName, e.TerminalCode,
            e.Action, e.EntityName, e.EntityId, e.Details, e.IpAddress, e.PreviousHash);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }

    /// <summary>Walk the chain and return the first broken row (or null if intact).</summary>
    public static async Task<AuditChainResult> VerifyAsync(IPosDbContext db, CancellationToken ct)
    {
        var rows = await db.AuditLogs.AsNoTracking()
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.CreatedAt, a.UserId, a.UserName, a.TerminalCode, a.Action,
                a.EntityName, a.EntityId, a.Details, a.IpAddress, a.PreviousHash, a.Hash })
            .ToListAsync(ct);

        if (rows.Count == 0) return new AuditChainResult(true, 0, null);

        var expectedPrevious = GenesisHash;
        foreach (var r in rows)
        {
            if (string.IsNullOrEmpty(r.Hash)) continue;

            if (r.PreviousHash != expectedPrevious)
                return new AuditChainResult(false, rows.Count, r.Id);

            var temp = new AuditLog
            {
                Id = r.Id, CreatedAt = r.CreatedAt, UserId = r.UserId, UserName = r.UserName,
                TerminalCode = r.TerminalCode, Action = r.Action, EntityName = r.EntityName,
                EntityId = r.EntityId, Details = r.Details, IpAddress = r.IpAddress,
                PreviousHash = r.PreviousHash,
            };
            var expected = ComputeHash(temp);
            if (r.Hash != expected)
                return new AuditChainResult(false, rows.Count, r.Id);

            expectedPrevious = r.Hash;
        }
        return new AuditChainResult(true, rows.Count, null);
    }
}

public sealed record AuditChainResult(bool IsValid, int TotalRows, Guid? FirstBrokenId);
