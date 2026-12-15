using CashierPos.Domain.Catalog;
using CashierPos.Domain.Promotions;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CashierPos.Desktop.Data;

/// <summary>Terminal configuration (server URL, terminal code, language, printers…), stored as key/value rows.</summary>
public sealed class AppSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

/// <summary>A user who signed in on this terminal while online. The password hash is created locally for offline sign-in.</summary>
public sealed class LocalUser
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = "";
    public List<string> Permissions { get; set; } = [];
    public string PasswordHash { get; set; } = "";
    public string PreferredCulture { get; set; } = "ar";
    public string? Token { get; set; }
    public DateTimeOffset? TokenExpiresAt { get; set; }
    public DateTimeOffset LastOnlineLogin { get; set; }
}

/// <summary>Managers allowed to approve discounts, with their PIN hash from the server.</summary>
public sealed class LocalManager
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PinHash { get; set; } = "";
}

/// <summary>Something created on this terminal that still has to reach the server.</summary>
public sealed class OutboxItem
{
    public const string ShiftKind = "shift";
    public const string InvoiceKind = "invoice";

    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public Guid EntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    public int Attempts { get; set; }
    /// <summary>Set when the server refused the item; it is not retried and shows in the invoices screen.</summary>
    public bool Failed { get; set; }
    public string? LastError { get; set; }
}

public sealed class LocalCounter
{
    public string Name { get; set; } = "";
    public long Value { get; set; }
}

/// <summary>
/// The terminal's own SQLite database: a copy of the catalog plus everything sold here.
/// Every sale is written here first, so the till keeps working without the server.
/// </summary>
public sealed class LocalDbContext(DbContextOptions<LocalDbContext> options) : DbContext(options)
{
    public static string DatabasePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CashierPos", "terminal.db");

    public static LocalDbContext Create(string? path = null)
    {
        var file = path ?? DatabasePath;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var options = new DbContextOptionsBuilder<LocalDbContext>().UseSqlite($"Data Source={file}").Options;
        return new LocalDbContext(options);
    }

    public DbSet<AppSetting> AppSettings => Set<AppSetting>();
    public DbSet<LocalUser> Users => Set<LocalUser>();
    public DbSet<LocalManager> Managers => Set<LocalManager>();
    public DbSet<OutboxItem> Outbox => Set<OutboxItem>();
    public DbSet<LocalCounter> Counters => Set<LocalCounter>();

    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<DiningTable> DiningTables => Set<DiningTable>();

    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<RestaurantOrder> RestaurantOrders => Set<RestaurantOrder>();
    public DbSet<RestaurantOrderLine> RestaurantOrderLines => Set<RestaurantOrderLine>();
    public DbSet<CashierPos.Domain.EInvoicing.EInvoiceDocument> EInvoiceDocuments => Set<CashierPos.Domain.EInvoicing.EInvoiceDocument>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // SQLite cannot sort or compare DateTimeOffset stored as text; store it as a number instead.
        builder.Properties<DateTimeOffset>().HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppSetting>().HasKey(x => x.Key);
        b.Entity<LocalUser>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.UserName).IsUnique(); });
        b.Entity<LocalManager>().HasKey(x => x.Id);
        b.Entity<OutboxItem>(e => { e.HasKey(x => x.Id); e.HasIndex(x => new { x.SentAt, x.Failed }); e.HasIndex(x => x.EntityId); });
        b.Entity<LocalCounter>().HasKey(x => x.Name);

        b.Entity<StoreSettings>(e => e.OwnsOne(x => x.EInvoicing, o => o.ToJson()));
        b.Entity<CashierPos.Domain.EInvoicing.EInvoiceDocument>(e =>
        {
            e.HasKey(x => x.InvoiceId);
            e.HasIndex(x => new { x.TerminalCode, x.Counter }).IsUnique();
        });
        b.Entity<Category>(e => e.OwnsMany(x => x.Translations, t => t.ToJson()));
        b.Entity<Product>(e =>
        {
            e.OwnsMany(x => x.Translations, t => t.ToJson());
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Barcodes).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ProductBarcode>(e => e.HasIndex(x => x.Code));

        b.Entity<Invoice>(e =>
        {
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.IssuedAt);
            e.HasIndex(x => x.ShiftId);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RestaurantOrder>(e =>
        {
            e.HasIndex(x => new { x.BusinessDate, x.OrderNumber }).IsUnique();
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RestaurantOrderId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
