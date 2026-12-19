using CashierPos.Api.Security;
using CashierPos.Application;
using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Application.Labels;
using CashierPos.Domain.Barcodes;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Promotions;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Api.Endpoints;

public sealed record CategoryDto(Guid Id, string Name, string DisplayName, Guid? ParentId, IReadOnlyList<Translation> Translations, bool IsActive);

public sealed record SaveCategoryRequest(string Name, List<Translation>? Translations, Guid? ParentId, bool IsActive = true);

public sealed record SaveProductRequest(
    string Sku, string Name, List<Translation>? Translations, Guid? CategoryId, string Unit, decimal Price, decimal Cost,
    decimal? TaxRate, bool TrackStock = true, decimal ReorderLevel = 0, bool IsActive = true,
    bool IsWeighed = false, string? ScaleCode = null, bool TrackExpiry = false,
    Guid? ParentProductId = null, string? Size = null, string? Color = null,
    string? PartNumber = null, string? Compatibility = null,
    bool TrackSerial = false, int WarrantyMonths = 0, List<string>? Barcodes = null);

public sealed record AddBarcodeRequest(string Code);

public sealed record RecipeItemRequest(Guid IngredientId, decimal Quantity);

public sealed record SavePromotionRequest(
    string Name, PromotionType Type, PromotionScope Scope, Guid? TargetId, decimal Value,
    int BuyQuantity = 0, int GetQuantity = 0, DateTimeOffset? StartsAt = null, DateTimeOffset? EndsAt = null,
    TimeOnly? DailyFrom = null, TimeOnly? DailyTo = null, decimal? MinInvoiceTotal = null, string? CouponCode = null,
    int Priority = 0, bool Stackable = false, bool IsActive = true);

public static class CatalogEndpoints
{
    public static RouteGroupBuilder MapCatalogEndpoints(this RouteGroupBuilder api)
    {
        // ----- Categories -----
        var categories = api.MapGroup("/categories").WithTags("Catalog").RequireAuthorization();

        categories.MapGet("/", async (IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
            TypedResults.Ok((await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct))
                .Select(c => new CategoryDto(c.Id, c.Name, c.DisplayName(me.Culture), c.ParentId, c.Translations, c.IsActive)).ToList()));

        categories.MapPost("/", async (SaveCategoryRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var category = new Category { Name = r.Name.Trim(), Translations = r.Translations ?? [], ParentId = r.ParentId, IsActive = r.IsActive };
            db.Categories.Add(category);
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/categories/{category.Id}",
                new CategoryDto(category.Id, category.Name, category.DisplayName(me.Culture), category.ParentId, category.Translations, category.IsActive));
        }).RequirePermission(Permissions.CatalogManage);

        categories.MapPut("/{id:guid}", async (Guid id, SaveCategoryRequest r, IPosDbContext db, CancellationToken ct) =>
        {
            var category = await db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw new DomainException(ErrorCodes.NotFound, id);
            category.Name = r.Name.Trim();
            category.Translations = r.Translations ?? [];
            category.ParentId = r.ParentId;
            category.IsActive = r.IsActive;
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.CatalogManage);

        // ----- Products -----
        var products = api.MapGroup("/products").WithTags("Catalog").RequireAuthorization();

        // Search by name (any language), SKU, barcode, part number or vehicle/model compatibility.
        products.MapGet("/", async (string? search, Guid? categoryId, bool? activeOnly, int? page, int? pageSize,
            IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var query = db.Products.AsNoTracking().Include(p => p.Barcodes).AsQueryable();
            if (activeOnly ?? true) query = query.Where(p => p.IsActive);
            if (categoryId is not null) query = query.Where(p => p.CategoryId == categoryId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                query = query.Where(p =>
                    p.Name.Contains(s) || p.Sku.Contains(s) ||
                    (p.PartNumber != null && p.PartNumber.Contains(s)) ||
                    (p.Compatibility != null && p.Compatibility.Contains(s)) ||
                    p.Barcodes.Any(b => b.Code == s) ||
                    p.Translations.Any(t => t.Value.Contains(s)));
            }

            var size = Math.Clamp(pageSize ?? 50, 1, 200);
            var skip = (Math.Max(page ?? 1, 1) - 1) * size;
            var items = await query.OrderBy(p => p.Name).Skip(skip).Take(size).ToListAsync(ct);
            return TypedResults.Ok(items.Select(p => p.ToDto(me.Culture)).ToList());
        });

        products.MapGet("/{id:guid}", async (Guid id, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var product = await db.Products.AsNoTracking().Include(p => p.Barcodes).FirstOrDefaultAsync(p => p.Id == id, ct)
                          ?? throw new DomainException(ErrorCodes.ProductNotFound, id);
            return TypedResults.Ok(product.ToDto(me.Culture));
        });

        // Fast lookup for the scanner at the till.
        products.MapGet("/by-barcode/{code}", async (string code, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var product = await db.Products.AsNoTracking().Include(p => p.Barcodes)
                              .FirstOrDefaultAsync(p => p.Barcodes.Any(b => b.Code == code), ct)
                          ?? throw new DomainException(ErrorCodes.ProductNotFound, code);
            return TypedResults.Ok(product.ToDto(me.Culture));
        });

        // Size × colour variants of a clothing or toy product.
        products.MapGet("/{id:guid}/variants", async (Guid id, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
            TypedResults.Ok((await db.Products.AsNoTracking().Include(p => p.Barcodes)
                    .Where(p => p.ParentProductId == id).OrderBy(p => p.Size).ThenBy(p => p.Color).ToListAsync(ct))
                .Select(p => p.ToDto(me.Culture)).ToList()));

        products.MapPost("/", async (SaveProductRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var settings = await db.GetSettingsAsync(ct);
            if (await db.Products.AnyAsync(p => p.Sku == r.Sku, ct)) throw new DomainException(ErrorCodes.DuplicateSku, r.Sku);

            var product = new Product();
            Apply(product, r, settings.DefaultTaxRate);
            EnsureZatcaRate(settings, product);
            foreach (var code in (r.Barcodes ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct())
            {
                await EnsureBarcodeFreeAsync(db, code, ct);
                product.Barcodes.Add(new ProductBarcode { ProductId = product.Id, Code = code });
            }

            db.Products.Add(product);
            db.AddAudit(me, "catalog.product.create", nameof(Product), product.Id, $"{product.Sku} @ {product.Price}");
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/products/{product.Id}", product.ToDto(me.Culture));
        }).RequirePermission(Permissions.CatalogManage);

        products.MapPut("/{id:guid}", async (Guid id, SaveProductRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var product = await db.Products.Include(p => p.Barcodes).FirstOrDefaultAsync(p => p.Id == id, ct)
                          ?? throw new DomainException(ErrorCodes.ProductNotFound, id);
            if (await db.Products.AnyAsync(p => p.Sku == r.Sku && p.Id != id, ct)) throw new DomainException(ErrorCodes.DuplicateSku, r.Sku);

            var oldPrice = product.Price;
            var oldSku = product.Sku;
            var oldCategoryId = product.CategoryId;
            var oldTaxRate = product.TaxRate;
            var oldActive = product.IsActive;
            Apply(product, r, product.TaxRate);
            EnsureZatcaRate(await db.GetSettingsAsync(ct), product);
            if (oldPrice != product.Price)
                db.AddAudit(me, "catalog.price.change", nameof(Product), product.Id, $"{oldPrice} → {product.Price}");

            var changes = new List<string>();
            if (oldSku != product.Sku) changes.Add($"sku {oldSku}→{product.Sku}");
            if (oldCategoryId != product.CategoryId) changes.Add($"cat {oldCategoryId}→{product.CategoryId}");
            if (oldTaxRate != product.TaxRate) changes.Add($"vat {oldTaxRate}→{product.TaxRate}");
            if (oldActive != product.IsActive) changes.Add($"active {oldActive}→{product.IsActive}");
            if (changes.Count > 0)
                db.AddAudit(me, "catalog.product.update", nameof(Product), product.Id, string.Join(", ", changes));

            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(product.ToDto(me.Culture));
        }).RequirePermission(Permissions.CatalogManage);

        products.MapPost("/{id:guid}/barcodes", async (Guid id, AddBarcodeRequest r, IPosDbContext db, CancellationToken ct) =>
        {
            var code = r.Code.Trim();
            if (!await db.Products.AnyAsync(p => p.Id == id, ct)) throw new DomainException(ErrorCodes.ProductNotFound, id);
            await EnsureBarcodeFreeAsync(db, code, ct);
            db.ProductBarcodes.Add(new ProductBarcode { ProductId = id, Code = code });
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(new { code });
        }).RequirePermission(Permissions.CatalogManage);

        // Creates an in-store EAN-13 (prefix 29) for items that came without a barcode.
        products.MapPost("/{id:guid}/barcodes/generate", async (Guid id, IPosDbContext db, CancellationToken ct) =>
        {
            if (!await db.Products.AnyAsync(p => p.Id == id, ct)) throw new DomainException(ErrorCodes.ProductNotFound, id);
            string code;
            do code = Ean13.InStore(Random.Shared.NextInt64(1, 9_999_999_999L));
            while (await db.ProductBarcodes.AnyAsync(b => b.Code == code, ct));

            db.ProductBarcodes.Add(new ProductBarcode { ProductId = id, Code = code });
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(new { code });
        }).RequirePermission(Permissions.CatalogManage);

        // Restaurant recipe: ingredients consumed per unit sold.
        products.MapPut("/{id:guid}/recipe", async (Guid id, List<RecipeItemRequest> items, IPosDbContext db, CancellationToken ct) =>
        {
            if (items.Any(i => i.Quantity <= 0)) throw new DomainException(ErrorCodes.InvalidQuantity);
            if (!await db.Products.AnyAsync(p => p.Id == id, ct)) throw new DomainException(ErrorCodes.ProductNotFound, id);
            var existing = await db.RecipeItems.Where(x => x.ProductId == id).ToListAsync(ct);
            db.RecipeItems.RemoveRange(existing);
            db.RecipeItems.AddRange(items.Select(i => new RecipeItem { ProductId = id, IngredientId = i.IngredientId, Quantity = i.Quantity }));
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.CatalogManage);

        // ----- Labels -----
        api.MapPost("/labels/zpl", async (LabelRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var settings = await db.GetSettingsAsync(ct);
            var items = await db.Products.AsNoTracking().Include(p => p.Barcodes)
                .Where(p => r.ProductIds.Contains(p.Id)).ToListAsync(ct);
            var labels = items
                .Where(p => p.Barcodes.Count > 0)
                .Select(p => new LabelItem(p.DisplayName(me.Culture), p.Price, p.Barcodes[0].Code));
            return TypedResults.Text(LabelService.ToZpl(labels, settings.Currency, r.Copies), "text/plain; charset=utf-8");
        }).WithTags("Catalog").RequirePermission(Permissions.CatalogManage);

        // ----- Offers & discounts -----
        var promotions = api.MapGroup("/promotions").WithTags("Promotions");

        promotions.MapGet("/", async (bool? activeOnly, IPosDbContext db, CancellationToken ct) =>
        {
            var query = db.Promotions.AsNoTracking();
            if (activeOnly ?? false) query = query.Where(p => p.IsActive);
            return TypedResults.Ok(await query.OrderByDescending(p => p.Priority).ThenBy(p => p.Name).ToListAsync(ct));
        }).RequireAuthorization();

        promotions.MapPost("/", async (SavePromotionRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var promotion = new Promotion();
            Apply(promotion, r);
            db.Promotions.Add(promotion);
            db.AddAudit(me, "promotions.create", nameof(Promotion), promotion.Id, promotion.Name);
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/promotions/{promotion.Id}", promotion);
        }).RequirePermission(Permissions.PromotionsManage);

        promotions.MapPut("/{id:guid}", async (Guid id, SavePromotionRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var promotion = await db.Promotions.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new DomainException(ErrorCodes.NotFound, id);
            Apply(promotion, r);
            db.AddAudit(me, "promotions.update", nameof(Promotion), promotion.Id, promotion.Name);
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(promotion);
        }).RequirePermission(Permissions.PromotionsManage);

        promotions.MapDelete("/{id:guid}", async (Guid id, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var promotion = await db.Promotions.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new DomainException(ErrorCodes.NotFound, id);
            promotion.IsActive = false; // kept for invoice history
            db.AddAudit(me, "promotions.deactivate", nameof(Promotion), promotion.Id, promotion.Name);
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        }).RequirePermission(Permissions.PromotionsManage);

        return api;
    }

    /// <summary>With Saudi e-invoicing on, only rates ZATCA accepts may be sold (BR-KSA-84).</summary>
    private static void EnsureZatcaRate(StoreSettings settings, Product product)
    {
        if (settings.ZatcaEnabled && !CashierPos.Zatca.ZatcaMapping.IsAllowedRate(product.TaxRate))
            throw new DomainException(ErrorCodes.EInvoicingInvalid, $"VAT rate {product.TaxRate}% is not accepted by ZATCA (only 15, 5 or 0%).");
    }

    private static void Apply(Product p, SaveProductRequest r, decimal defaultTaxRate)
    {
        p.Sku = r.Sku.Trim();
        p.Name = r.Name.Trim();
        p.Translations = r.Translations ?? [];
        p.CategoryId = r.CategoryId;
        p.Unit = string.IsNullOrWhiteSpace(r.Unit) ? "pcs" : r.Unit;
        p.Price = r.Price;
        p.Cost = r.Cost;
        p.TaxRate = r.TaxRate ?? defaultTaxRate;
        p.TrackStock = r.TrackStock;
        p.ReorderLevel = r.ReorderLevel;
        p.IsActive = r.IsActive;
        p.IsWeighed = r.IsWeighed;
        p.ScaleCode = r.ScaleCode;
        p.TrackExpiry = r.TrackExpiry;
        p.ParentProductId = r.ParentProductId;
        p.Size = r.Size;
        p.Color = r.Color;
        p.PartNumber = r.PartNumber;
        p.Compatibility = r.Compatibility;
        p.TrackSerial = r.TrackSerial;
        p.WarrantyMonths = r.WarrantyMonths;
    }

    private static void Apply(Promotion p, SavePromotionRequest r)
    {
        p.Name = r.Name.Trim();
        p.Type = r.Type;
        p.Scope = r.Scope;
        p.TargetId = r.Scope == PromotionScope.Invoice ? null : r.TargetId;
        p.Value = r.Value;
        p.BuyQuantity = r.BuyQuantity;
        p.GetQuantity = r.GetQuantity;
        p.StartsAt = r.StartsAt;
        p.EndsAt = r.EndsAt;
        p.DailyFrom = r.DailyFrom;
        p.DailyTo = r.DailyTo;
        p.MinInvoiceTotal = r.MinInvoiceTotal;
        p.CouponCode = string.IsNullOrWhiteSpace(r.CouponCode) ? null : r.CouponCode.Trim();
        p.Priority = r.Priority;
        p.Stackable = r.Stackable;
        p.IsActive = r.IsActive;
    }

    private static async Task EnsureBarcodeFreeAsync(IPosDbContext db, string code, CancellationToken ct)
    {
        if (await db.ProductBarcodes.AnyAsync(b => b.Code == code, ct))
            throw new DomainException(ErrorCodes.DuplicateBarcode, code);
    }
}
