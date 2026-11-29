using CashierPos.Application.Abstractions;
using CashierPos.Application.Inventory;
using CashierPos.Domain.Barcodes;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Inventory;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Infrastructure.Persistence;

public static class DbSeeder
{
    /// <summary>
    /// Creates roles, the first owner account, store settings and the main warehouse.
    /// With <paramref name="sampleData"/> (Development only) it also adds a few products and tables.
    /// Default login: admin / Admin@123, manager PIN 1234. Change both after first login.
    /// </summary>
    public static async Task SeedAsync(PosDbContext db, IPasswordHashing hashing, bool sampleData, CancellationToken ct = default)
    {
        if (!await db.Roles.AnyAsync(ct))
        {
            var owner = new Role { Name = "Owner", Permissions = [.. Permissions.All] };
            var manager = new Role
            {
                Name = "Manager",
                Permissions = Permissions.All.Where(p => p is not (Permissions.UsersManage or Permissions.SettingsManage)).ToList(),
            };
            var cashier = new Role { Name = "Cashier", Permissions = [Permissions.SalesCheckout, Permissions.ShiftManage, Permissions.RestaurantOrders] };
            var waiter = new Role { Name = "Waiter", Permissions = [Permissions.RestaurantOrders, Permissions.SalesCheckout, Permissions.ShiftManage] };
            var kitchen = new Role { Name = "Kitchen", Permissions = [Permissions.RestaurantKitchen] };
            var stockKeeper = new Role { Name = "StockKeeper", Permissions = [Permissions.InventoryManage, Permissions.CatalogManage] };
            db.Roles.AddRange(owner, manager, cashier, waiter, kitchen, stockKeeper);

            db.Users.Add(new AppUser
            {
                UserName = "admin",
                DisplayName = "Administrator",
                PasswordHash = hashing.Hash("Admin@123"),
                PinHash = hashing.Hash("1234"),
                RoleId = owner.Id,
                PreferredCulture = "ar",
            });
        }

        if (!await db.StoreSettings.AnyAsync(ct))
            db.StoreSettings.Add(new StoreSettings { EnabledFeatures = Features.DefaultsFor(BusinessProfile.Retail) });

        if (!await db.Warehouses.AnyAsync(ct))
            db.Warehouses.Add(new Warehouse { Name = "Main", IsDefault = true });

        await db.SaveChangesAsync(ct);

        if (sampleData && !await db.Products.AnyAsync(ct))
            await SeedSampleDataAsync(db, ct);
    }

    private static async Task SeedSampleDataAsync(PosDbContext db, CancellationToken ct)
    {
        var drinks = new Category { Name = "Drinks", Translations = [Ar("مشروبات")] };
        var grocery = new Category { Name = "Grocery", Translations = [Ar("بقالة")] };
        var cafe = new Category { Name = "Café menu", Translations = [Ar("قائمة الكافيه")] };
        db.Categories.AddRange(drinks, grocery, cafe);

        var water = CreateProduct("WATER-600", "Mineral water 600ml", "مياه معدنية 600 مل", drinks, 10m, 6m, Ean13.Create("622100000001"));
        var juice = CreateProduct("JUICE-1L", "Orange juice 1L", "عصير برتقال 1 لتر", drinks, 45m, 30m, Ean13.Create("622100000002"));
        var tomatoes = CreateProduct("VEG-TOM", "Tomatoes (kg)", "طماطم (كجم)", grocery, 25m, 15m, barcode: null);
        tomatoes.Unit = "kg";
        tomatoes.IsWeighed = true;
        tomatoes.ScaleCode = "00001";
        var milk = CreateProduct("MILK-1L", "Milk 1L", "لبن 1 لتر", grocery, 40m, 30m, Ean13.Create("622100000003"));
        milk.TrackExpiry = true;
        var coffeeBeans = CreateProduct("ING-COFFEE", "Coffee beans (kg)", "بن (كجم)", grocery, 600m, 400m, barcode: null);
        coffeeBeans.Unit = "kg";
        coffeeBeans.IsActive = false; // ingredient only, not sold at the till

        var espresso = CreateProduct("CAFE-ESP", "Espresso", "إسبريسو", cafe, 35m, 0m, barcode: null);
        espresso.TrackStock = false;
        var latte = CreateProduct("CAFE-LAT", "Latte", "لاتيه", cafe, 55m, 0m, barcode: null);
        latte.TrackStock = false;

        db.Products.AddRange(water, juice, tomatoes, milk, coffeeBeans, espresso, latte);

        // Recipes: each coffee consumes beans (and milk for the latte).
        db.RecipeItems.AddRange(
            new RecipeItem { ProductId = espresso.Id, IngredientId = coffeeBeans.Id, Quantity = 0.018m },
            new RecipeItem { ProductId = latte.Id, IngredientId = coffeeBeans.Id, Quantity = 0.018m },
            new RecipeItem { ProductId = latte.Id, IngredientId = milk.Id, Quantity = 0.2m });

        for (var i = 1; i <= 8; i++)
            db.DiningTables.Add(new DiningTable { Number = i.ToString(), Area = i <= 4 ? "Indoor" : "Terrace", Seats = 4 });

        var warehouse = await db.Warehouses.FirstAsync(w => w.IsDefault, ct);
        foreach (var (product, qty) in new[] { (water, 200m), (juice, 50m), (tomatoes, 40m), (milk, 30m), (coffeeBeans, 5m) })
            await StockLedger.ApplyAsync(db, product.Id, warehouse.Id, qty, StockMovementType.Purchase, "SEED", null, allowNegative: true, ct: ct);

        await db.SaveChangesAsync(ct);
    }

    private static Translation Ar(string value) => new() { Culture = "ar", Value = value };

    private static Product CreateProduct(string sku, string name, string arabicName, Category category, decimal price, decimal cost, string? barcode)
    {
        var product = new Product
        {
            Sku = sku,
            Name = name,
            Translations = [Ar(arabicName)],
            CategoryId = category.Id,
            Price = price,
            Cost = cost,
            TaxRate = 14m,
        };
        if (barcode is not null) product.Barcodes.Add(new ProductBarcode { ProductId = product.Id, Code = barcode });
        return product;
    }
}
