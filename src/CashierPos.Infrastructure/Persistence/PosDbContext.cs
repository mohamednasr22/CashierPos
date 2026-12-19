using CashierPos.Application.Abstractions;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Inventory;
using CashierPos.Domain.Promotions;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Infrastructure.Persistence;

public sealed class PosDbContext(DbContextOptions<PosDbContext> options) : DbContext(options), IPosDbContext
{
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductBarcode> ProductBarcodes => Set<ProductBarcode>();
    public DbSet<RecipeItem> RecipeItems => Set<RecipeItem>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<StockLevel> StockLevels => Set<StockLevel>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<InvoiceSequence> InvoiceSequences => Set<InvoiceSequence>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<DiningTable> DiningTables => Set<DiningTable>();
    public DbSet<RestaurantOrder> RestaurantOrders => Set<RestaurantOrder>();
    public DbSet<RestaurantOrderLine> RestaurantOrderLines => Set<RestaurantOrderLine>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<CashierPos.Domain.EInvoicing.EInvoiceDocument> EInvoiceDocuments => Set<CashierPos.Domain.EInvoicing.EInvoiceDocument>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Money and quantities (weighed items need 3 decimals).
        builder.Properties<decimal>().HavePrecision(18, 3);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<StoreSettings>(e =>
        {
            e.Property(x => x.StoreName).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(8);
            e.Property(x => x.DefaultCulture).HasMaxLength(10);
            e.Property(x => x.ScaleWeightPrefix).HasMaxLength(2);
            e.Property(x => x.ScalePricePrefix).HasMaxLength(2);
            e.OwnsOne(x => x.EInvoicing, o => o.ToJson());
        });

        b.Entity<CashierPos.Domain.EInvoicing.EInvoiceDocument>(e =>
        {
            e.HasKey(x => x.InvoiceId);
            e.Property(x => x.InvoiceNumber).HasMaxLength(64);
            e.Property(x => x.TerminalCode).HasMaxLength(16);
            e.Property(x => x.PreviousHash).HasMaxLength(128);
            e.Property(x => x.Hash).HasMaxLength(128);
            e.HasIndex(x => new { x.TerminalCode, x.Counter }).IsUnique();
            e.HasIndex(x => x.Status);
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.OwnsMany(x => x.Translations, t => t.ToJson());
        });

        b.Entity<Product>(e =>
        {
            e.Property(x => x.Sku).HasMaxLength(64);
            e.HasIndex(x => x.Sku).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Name);
            e.Property(x => x.Unit).HasMaxLength(16);
            e.Property(x => x.ScaleCode).HasMaxLength(5);
            e.HasIndex(x => x.ScaleCode);
            e.Property(x => x.PartNumber).HasMaxLength(64);
            e.HasIndex(x => x.PartNumber);
            e.Property(x => x.Compatibility).HasMaxLength(1000);
            e.Property(x => x.Size).HasMaxLength(32);
            e.Property(x => x.Color).HasMaxLength(32);
            e.HasIndex(x => x.ParentProductId);
            e.OwnsMany(x => x.Translations, t => t.ToJson());
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Barcodes).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProductBarcode>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(64);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<RecipeItem>(e => e.HasIndex(x => x.ProductId));

        b.Entity<Warehouse>(e => e.Property(x => x.Name).HasMaxLength(100));

        b.Entity<StockLevel>(e =>
        {
            e.HasKey(x => new { x.ProductId, x.WarehouseId });
            e.Property(x => x.RowVersion).IsRowVersion();
        });

        b.Entity<StockMovement>(e =>
        {
            e.HasIndex(x => new { x.ProductId, x.CreatedAt });
            e.Property(x => x.Reference).HasMaxLength(64);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.BatchNo).HasMaxLength(64);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
        });

        b.Entity<Invoice>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(32);
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.IssuedAt);
            e.HasIndex(x => x.ShiftId);
            e.Property(x => x.TerminalCode).HasMaxLength(16);
            e.Property(x => x.CashierName).HasMaxLength(100);
            e.Property(x => x.TableNumber).HasMaxLength(16);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.CustomerPhone).HasMaxLength(32);
            e.Property(x => x.OriginalInvoiceNumber).HasMaxLength(32);
            e.Property(x => x.ApprovedBy).HasMaxLength(100);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InvoiceLine>(e =>
        {
            e.Property(x => x.ProductName).HasMaxLength(200);
            e.Property(x => x.Barcode).HasMaxLength(64);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.SerialNumber).HasMaxLength(100);
            e.HasIndex(x => x.ProductId);
        });

        b.Entity<Payment>(e => e.Property(x => x.Reference).HasMaxLength(100));

        b.Entity<InvoiceSequence>(e =>
        {
            e.HasKey(x => x.TerminalCode);
            e.Property(x => x.TerminalCode).HasMaxLength(16);
        });

        b.Entity<Shift>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.TerminalCode, x.ClosedAt });
            e.Property(x => x.UserName).HasMaxLength(100);
            e.Property(x => x.TerminalCode).HasMaxLength(16);
        });

        b.Entity<Promotion>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.CouponCode).HasMaxLength(50);
            e.HasIndex(x => x.CouponCode);
        });

        b.Entity<DiningTable>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(16);
            e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.Area).HasMaxLength(100);
        });

        b.Entity<RestaurantOrder>(e =>
        {
            e.HasIndex(x => new { x.BusinessDate, x.OrderNumber }).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.TableNumber).HasMaxLength(16);
            e.Property(x => x.CustomerName).HasMaxLength(200);
            e.Property(x => x.CustomerPhone).HasMaxLength(32);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.RestaurantOrderId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<RestaurantOrderLine>(e =>
        {
            e.Property(x => x.ProductName).HasMaxLength(200);
            e.Property(x => x.Modifiers).HasMaxLength(500);
            e.Property(x => x.Note).HasMaxLength(500);
        });

        b.Entity<Role>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<AppUser>(e =>
        {
            e.ToTable("Users");
            e.Property(x => x.UserName).HasMaxLength(100);
            e.HasIndex(x => x.UserName).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(200);
            e.Property(x => x.PreferredCulture).HasMaxLength(10);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.Action);
            e.HasIndex(x => x.UserId);
            e.Property(x => x.UserName).HasMaxLength(100);
            e.Property(x => x.TerminalCode).HasMaxLength(16);
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.EntityName).HasMaxLength(100);
            e.Property(x => x.EntityId).HasMaxLength(64);
            e.Property(x => x.Details).HasMaxLength(2000);
            e.Property(x => x.IpAddress).HasMaxLength(64);
            e.Property(x => x.UserAgent).HasMaxLength(200);
            e.Property(x => x.PreviousHash).HasMaxLength(64);
            e.Property(x => x.Hash).HasMaxLength(64);
        });
    }
}
