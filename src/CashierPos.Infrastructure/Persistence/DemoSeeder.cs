using CashierPos.Application.Inventory;
using CashierPos.Domain.Barcodes;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Inventory;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Infrastructure.Persistence;

/// <summary>
/// Rich, sales-demo catalogue: ~75 supermarket items across 11 categories, each with a barcode and
/// opening stock. Idempotent — products already present (matched by SKU) and categories already present
/// (matched by name) are left untouched, so it is safe to run repeatedly against an existing database.
/// </summary>
public static class DemoSeeder
{
    public static async Task SeedAsync(PosDbContext db, CancellationToken ct = default)
    {
        var categories = await EnsureCategoriesAsync(db, ct);
        var warehouse = await db.Warehouses.FirstOrDefaultAsync(w => w.IsDefault, ct)
                        ?? await db.Warehouses.FirstOrDefaultAsync(ct)
                        ?? throw new InvalidOperationException("No warehouse found. Run the main seeder first.");

        var existingSkus = await db.Products.Select(p => p.Sku).ToListAsync(ct);
        var skuSet = new HashSet<string>(existingSkus, StringComparer.OrdinalIgnoreCase);

        // Sequence for in-store EAN-13 barcodes (prefix 29...). Offset by current product count to avoid clashes.
        long barcodeSeq = await db.Products.CountAsync(ct) + 1000;

        var added = new List<(Product Product, decimal Stock)>();
        foreach (var spec in Catalogue)
        {
            if (skuSet.Contains(spec.Sku)) continue;

            var product = new Product
            {
                Sku = spec.Sku,
                Name = spec.NameEn,
                Translations = [new Translation { Culture = "ar", Value = spec.NameAr }],
                CategoryId = categories[spec.Category].Id,
                Price = spec.Price,
                Cost = spec.Cost,
                TaxRate = 14m,
                Unit = spec.Weighed ? "kg" : "pcs",
                IsWeighed = spec.Weighed,
                ScaleCode = spec.Weighed ? (barcodeSeq % 100000).ToString("D5") : null,
                TrackExpiry = spec.Perishable,
                ReorderLevel = spec.Weighed ? 5m : 10m,
            };
            product.Barcodes.Add(new ProductBarcode { ProductId = product.Id, Code = Ean13.InStore(barcodeSeq++) });

            db.Products.Add(product);
            skuSet.Add(spec.Sku);
            added.Add((product, spec.Stock));
        }

        await db.SaveChangesAsync(ct);

        foreach (var (product, stock) in added)
        {
            if (stock <= 0) continue;
            await StockLedger.ApplyAsync(db, product.Id, warehouse.Id, stock, StockMovementType.Purchase,
                "DEMO", userId: null, allowNegative: true, ct: ct);
        }
        await db.SaveChangesAsync(ct);

        Console.WriteLine($"Demo seeder: added {added.Count} product(s); catalogue now has {await db.Products.CountAsync(ct)} item(s).");
    }

    private static async Task<Dictionary<string, Category>> EnsureCategoriesAsync(PosDbContext db, CancellationToken ct)
    {
        var wanted = new (string Key, string NameEn, string NameAr)[]
        {
            ("beverages", "Beverages", "مشروبات"),
            ("dairy", "Dairy & Eggs", "ألبان وبيض"),
            ("bakery", "Bakery", "مخبوزات"),
            ("snacks", "Snacks & Sweets", "وجبات خفيفة وحلويات"),
            ("produce", "Fruits & Vegetables", "خضار وفواكه"),
            ("meat", "Meat & Poultry", "لحوم ودواجن"),
            ("pantry", "Pantry & Canned", "بقالة ومعلبات"),
            ("frozen", "Frozen Food", "أطعمة مجمدة"),
            ("cleaning", "Cleaning & Household", "منظفات ومستلزمات منزلية"),
            ("personal", "Personal Care", "العناية الشخصية"),
            ("baby", "Baby Care", "مستلزمات الأطفال"),
        };

        var existing = await db.Categories.ToListAsync(ct);
        var map = new Dictionary<string, Category>();
        foreach (var (key, nameEn, nameAr) in wanted)
        {
            var cat = existing.FirstOrDefault(c => string.Equals(c.Name, nameEn, StringComparison.OrdinalIgnoreCase));
            if (cat is null)
            {
                cat = new Category { Name = nameEn, Translations = [new Translation { Culture = "ar", Value = nameAr }] };
                db.Categories.Add(cat);
            }
            map[key] = cat;
        }
        await db.SaveChangesAsync(ct);
        return map;
    }

    private record Item(
        string Sku, string NameEn, string NameAr, string Category,
        decimal Price, decimal Cost, decimal Stock, bool Weighed = false, bool Perishable = false);

    private static readonly Item[] Catalogue =
    [
        // Beverages
        new("BEV-WAT-600", "Mineral Water 600ml", "مياه معدنية 600 مل", "beverages", 8m, 5m, 300),
        new("BEV-WAT-1_5", "Mineral Water 1.5L", "مياه معدنية 1.5 لتر", "beverages", 12m, 8m, 240),
        new("BEV-COLA-330", "Cola Can 330ml", "كولا علبة 330 مل", "beverages", 15m, 10m, 360),
        new("BEV-COLA-1L", "Cola 1L", "كولا 1 لتر", "beverages", 28m, 19m, 180),
        new("BEV-ORJ-1L", "Orange Juice 1L", "عصير برتقال 1 لتر", "beverages", 45m, 30m, 120, Perishable: true),
        new("BEV-MNG-1L", "Mango Nectar 1L", "عصير مانجو 1 لتر", "beverages", 48m, 32m, 110, Perishable: true),
        new("BEV-TEA-100", "Black Tea 100 bags", "شاي أسود 100 فتلة", "beverages", 65m, 45m, 90),
        new("BEV-COF-200", "Instant Coffee 200g", "قهوة سريعة 200 جم", "beverages", 120m, 85m, 70),
        new("BEV-ENRG-250", "Energy Drink 250ml", "مشروب طاقة 250 مل", "beverages", 35m, 24m, 150),
        new("BEV-MILK-1L", "UHT Milk 1L", "لبن طويل الأجل 1 لتر", "beverages", 40m, 28m, 160, Perishable: true),

        // Dairy & Eggs
        new("DRY-MILK-1L", "Fresh Milk 1L", "لبن طازج 1 لتر", "dairy", 42m, 30m, 90, Perishable: true),
        new("DRY-YOG-170", "Yogurt 170g", "زبادي 170 جم", "dairy", 12m, 8m, 200, Perishable: true),
        new("DRY-CHE-250", "White Cheese 250g", "جبنة بيضاء 250 جم", "dairy", 55m, 40m, 80, Perishable: true),
        new("DRY-CHE-RUM", "Roumy Cheese (kg)", "جبنة رومي (كجم)", "dairy", 320m, 240m, 25, Weighed: true, Perishable: true),
        new("DRY-BUT-200", "Butter 200g", "زبدة 200 جم", "dairy", 85m, 62m, 70, Perishable: true),
        new("DRY-EGG-30", "Eggs (tray of 30)", "بيض (طبق 30)", "dairy", 150m, 120m, 60, Perishable: true),
        new("DRY-CRM-100", "Cooking Cream 100ml", "كريمة طهي 100 مل", "dairy", 22m, 15m, 120, Perishable: true),

        // Bakery
        new("BAK-BRD-BAL", "Baladi Bread (5)", "عيش بلدي (5 أرغفة)", "bakery", 5m, 3m, 200, Perishable: true),
        new("BAK-BRD-TST", "Toast Bread", "عيش توست", "bakery", 20m, 13m, 90, Perishable: true),
        new("BAK-CRS-6", "Croissant (6)", "كرواسون (6)", "bakery", 48m, 33m, 60, Perishable: true),
        new("BAK-CAKE-SLC", "Cake Slice", "شريحة كيك", "bakery", 25m, 16m, 70, Perishable: true),
        new("BAK-RUSK-300", "Rusk 300g", "بقسماط 300 جم", "bakery", 30m, 20m, 80),

        // Snacks & Sweets
        new("SNK-CHP-70", "Potato Chips 70g", "شيبسي 70 جم", "snacks", 15m, 10m, 300),
        new("SNK-CHO-BAR", "Chocolate Bar", "لوح شوكولاتة", "snacks", 22m, 15m, 260),
        new("SNK-BIS-PKT", "Biscuits Pack", "بسكويت", "snacks", 10m, 6m, 320),
        new("SNK-WAF-PKT", "Wafer Pack", "ويفر", "snacks", 12m, 8m, 240),
        new("SNK-NUT-250", "Mixed Nuts 250g", "مكسرات مشكلة 250 جم", "snacks", 120m, 90m, 60),
        new("SNK-GUM-PKT", "Chewing Gum", "لبان", "snacks", 5m, 3m, 400),
        new("SNK-DAT-500", "Dates 500g", "تمر 500 جم", "snacks", 70m, 50m, 90),

        // Fruits & Vegetables (weighed)
        new("VEG-TOM", "Tomatoes (kg)", "طماطم (كجم)", "produce", 20m, 12m, 120, Weighed: true, Perishable: true),
        new("VEG-POT", "Potatoes (kg)", "بطاطس (كجم)", "produce", 18m, 11m, 150, Weighed: true, Perishable: true),
        new("VEG-ONI", "Onions (kg)", "بصل (كجم)", "produce", 16m, 10m, 140, Weighed: true, Perishable: true),
        new("VEG-CUC", "Cucumber (kg)", "خيار (كجم)", "produce", 22m, 14m, 80, Weighed: true, Perishable: true),
        new("FRT-BAN", "Bananas (kg)", "موز (كجم)", "produce", 30m, 20m, 100, Weighed: true, Perishable: true),
        new("FRT-APP", "Apples (kg)", "تفاح (كجم)", "produce", 55m, 40m, 90, Weighed: true, Perishable: true),
        new("FRT-ORN", "Oranges (kg)", "برتقال (كجم)", "produce", 28m, 18m, 110, Weighed: true, Perishable: true),
        new("FRT-GRP", "Grapes (kg)", "عنب (كجم)", "produce", 60m, 44m, 50, Weighed: true, Perishable: true),

        // Meat & Poultry (weighed)
        new("MET-BEEF", "Beef (kg)", "لحم بقري (كجم)", "meat", 380m, 300m, 40, Weighed: true, Perishable: true),
        new("MET-CHIK", "Whole Chicken (kg)", "دجاج كامل (كجم)", "meat", 110m, 85m, 60, Weighed: true, Perishable: true),
        new("MET-CHBR", "Chicken Breast (kg)", "صدور دجاج (كجم)", "meat", 160m, 125m, 45, Weighed: true, Perishable: true),
        new("MET-SAUS-1", "Sausages 1kg", "سجق 1 كجم", "meat", 180m, 140m, 50, Perishable: true),
        new("MET-FISH", "Tilapia Fish (kg)", "سمك بلطي (كجم)", "meat", 90m, 70m, 35, Weighed: true, Perishable: true),

        // Pantry & Canned
        new("PAN-RICE-1", "Rice 1kg", "أرز 1 كجم", "pantry", 35m, 25m, 200),
        new("PAN-PAST-400", "Pasta 400g", "مكرونة 400 جم", "pantry", 18m, 12m, 220),
        new("PAN-SUG-1", "Sugar 1kg", "سكر 1 كجم", "pantry", 32m, 24m, 200),
        new("PAN-OIL-1", "Sunflower Oil 1L", "زيت عباد الشمس 1 لتر", "pantry", 75m, 58m, 150),
        new("PAN-FLR-1", "Flour 1kg", "دقيق 1 كجم", "pantry", 22m, 16m, 180),
        new("PAN-SALT-1", "Salt 1kg", "ملح 1 كجم", "pantry", 8m, 5m, 160),
        new("PAN-TUNA-140", "Tuna Can 140g", "تونة علبة 140 جم", "pantry", 38m, 28m, 180),
        new("PAN-BEAN-400", "Fava Beans Can 400g", "فول معلب 400 جم", "pantry", 20m, 13m, 170),
        new("PAN-TOMP-320", "Tomato Paste 320g", "صلصة طماطم 320 جم", "pantry", 16m, 10m, 190),
        new("PAN-LENT-500", "Lentils 500g", "عدس 500 جم", "pantry", 28m, 20m, 120),
        new("PAN-HONEY-900", "Honey 900g", "عسل 900 جم", "pantry", 140m, 105m, 60),
        new("PAN-JAM-350", "Strawberry Jam 350g", "مربى فراولة 350 جم", "pantry", 42m, 30m, 90),

        // Frozen
        new("FRZ-VEG-400", "Frozen Mixed Veg 400g", "خضار مشكل مجمد 400 جم", "frozen", 35m, 25m, 100, Perishable: true),
        new("FRZ-FRI-1", "Frozen Fries 1kg", "بطاطس مقلية مجمدة 1 كجم", "frozen", 55m, 40m, 110, Perishable: true),
        new("FRZ-NUG-400", "Chicken Nuggets 400g", "ناجتس دجاج 400 جم", "frozen", 85m, 62m, 80, Perishable: true),
        new("FRZ-ICE-1", "Ice Cream 1L", "آيس كريم 1 لتر", "frozen", 70m, 50m, 70, Perishable: true),
        new("FRZ-PIZ-1", "Frozen Pizza", "بيتزا مجمدة", "frozen", 65m, 47m, 60, Perishable: true),

        // Cleaning & Household
        new("CLN-DISH-1", "Dish Soap 1L", "سائل غسيل أطباق 1 لتر", "cleaning", 40m, 28m, 130),
        new("CLN-LAUN-1", "Laundry Detergent 1kg", "مسحوق غسيل 1 كجم", "cleaning", 90m, 68m, 100),
        new("CLN-BLCH-1", "Bleach 1L", "كلور 1 لتر", "cleaning", 25m, 17m, 140),
        new("CLN-TISS-BOX", "Tissue Box", "علبة مناديل", "cleaning", 18m, 12m, 220),
        new("CLN-TOIL-6", "Toilet Paper (6)", "ورق تواليت (6)", "cleaning", 60m, 44m, 120),
        new("CLN-FOIL-10", "Aluminum Foil 10m", "ورق ألومنيوم 10 م", "cleaning", 45m, 33m, 90),
        new("CLN-SPON-3", "Sponges (3)", "إسفنج (3)", "cleaning", 15m, 9m, 160),

        // Personal Care
        new("PER-SHMP-400", "Shampoo 400ml", "شامبو 400 مل", "personal", 70m, 50m, 110),
        new("PER-SOAP-BAR", "Soap Bar", "صابونة", "personal", 12m, 8m, 240),
        new("PER-TOOT-100", "Toothpaste 100ml", "معجون أسنان 100 مل", "personal", 35m, 24m, 140),
        new("PER-TOOB-1", "Toothbrush", "فرشاة أسنان", "personal", 20m, 13m, 160),
        new("PER-DEOD-150", "Deodorant 150ml", "مزيل عرق 150 مل", "personal", 55m, 40m, 100),
        new("PER-RAZ-5", "Razors (5)", "شفرات حلاقة (5)", "personal", 48m, 35m, 90),

        // Baby Care
        new("BAB-DIAP-M", "Diapers Medium (30)", "حفاضات مقاس وسط (30)", "baby", 180m, 140m, 70),
        new("BAB-WIPE-72", "Baby Wipes (72)", "مناديل أطفال (72)", "baby", 55m, 40m, 110),
        new("BAB-FORM-400", "Baby Formula 400g", "لبن أطفال 400 جم", "baby", 220m, 175m, 50, Perishable: true),
    ];
}
