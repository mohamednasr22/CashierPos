# CashierPos — ASP.NET Core 11 cashier / POS backend

One system for restaurants & cafés, clothing & toy stores, groceries & supermarkets, accessories & spare parts,
and electrical / appliance / furniture stores. A **business profile** switches the extra features on.

## Requirements

- .NET 11 SDK (11.0.100 or later) — `dotnet --list-sdks`
- SQL Server 2019+ (Express / Developer / LocalDB all work)
- Visual Studio 2026 or VS Code with C# Dev Kit

## Run it

```powershell
cd D:\2026last\CashierPos
dotnet restore
dotnet build
dotnet test
dotnet run --project src/CashierPos.Api --launch-profile https
```

- The connection string is in `src/CashierPos.Api/appsettings.json` (`ConnectionStrings:Pos`, default `Server=.`).
  For LocalDB use `Server=(localdb)\MSSQLLocalDB;Database=CashierPos;Trusted_Connection=True;TrustServerCertificate=True`.
- On first start the database is created and seeded. In Development you also get sample products, recipes and tables 1–8.
- Default login: **admin / Admin@123**, manager PIN **1234**. Change both straight away.
- OpenAPI document: `https://localhost:7150/openapi/v1.json`. Try every flow with `src/CashierPos.Api/CashierPos.Api.http`.

### Migrations (recommended before production)

The first run uses `EnsureCreated`. To switch to migrations, drop the dev database once, then:

```powershell
dotnet tool install --global dotnet-ef
dotnet ef migrations add Initial --project src/CashierPos.Infrastructure --startup-project src/CashierPos.Api --output-dir Persistence/Migrations
```

From then on the API applies migrations automatically at startup.

### Production secrets

```powershell
dotnet user-secrets set "Jwt:Key" "<at least 32 random characters>" --project src/CashierPos.Api
# or environment variable Jwt__Key
```

## Solution layout

| Project | Contents |
|---|---|
| `CashierPos.Domain` | Entities and business rules: products & variants, barcodes (EAN-13, scale labels), stock, invoices, shifts, promotions, restaurant orders, users/roles/permissions, audit |
| `CashierPos.Application` | Discount engine, invoice calculator (tax, discount allocation), checkout & returns, shifts (X/Z reports), inventory, restaurant service, reports, ZPL labels |
| `CashierPos.Infrastructure` | EF Core 11 + SQL Server, per-terminal invoice numbering, password/PIN hashing, seeding |
| `CashierPos.Api` | Minimal APIs, JWT auth, permission policies, Arabic/English localization, receipt text |
| `CashierPos.Tests` | xUnit tests for pricing, barcodes and the dine-in / takeaway rules |

## Features

- **Sales:** barcode or product id, weighed items from scale barcodes, split payments (cash/card/wallet/store credit), change from cash only, manual discount with **manager PIN** above the cashier limit, returns linked to the original invoice.
- **Invoices saved automatically:** every sale is written in one transaction with a per-terminal number (`T01-000154`) and is never edited; corrections are return invoices. Receipt reprint at `GET /api/invoices/{id}/receipt`.
- **Inventory:** stock movements as the source of truth, goods receipt with weighted average cost, adjustments with reasons, low-stock list, batches/expiry, serial numbers, multiple warehouses.
- **Barcodes:** lookup, in-store EAN-13 generation (prefix 29), scale labels (prefix 21 = weight, 22 = price), ZPL label printing.
- **Offers & discounts:** % off, amount off, buy X get Y, product / category / invoice scope, coupons, date range, daily window (happy hour), minimum invoice total, priority and stacking rules.
- **Restaurant & café — dine-in and takeaway:**
  - Dine-in: table → items + modifiers → kitchen → served → more rounds → pay at the end (several payments = split bill) → table freed.
  - Takeaway: name/phone → items → **pay first** → kitchen → ready (call **#42**) → handed over.
  - One kitchen queue for both, tickets show `Table 5` or `#42`; recipes deduct ingredients; type can switch before payment.
- **Reports:** sales grouped **daily / weekly / monthly**, by payment method, cashier and order type, profit (with `reports.profit`), top products, low stock, audit log.
- **Permissions:** roles Owner, Manager, Cashier, Waiter, Kitchen, StockKeeper; 15 fine-grained permissions; audit trail for overrides, returns, price changes and shift closing.
- **Languages:** Arabic (default) and English messages and receipts; send `Accept-Language: en` or `?culture=en`.
  Add a language by copying `Resources/SharedResource.resx` to `SharedResource.<code>.resx` and adding the code to `Localization:Cultures`.
  Product and category names are stored per language.

## Business profiles

`PUT /api/settings` with `profile` = `Restaurant`, `ClothingAndToys`, `Grocery`, `SpareParts`, `ElectricalAndFurniture` or `Retail`
sets the default feature list (`GET /api/settings/profiles` shows them); you can also pass `enabledFeatures` yourself.

## Desktop till app (WPF, offline-first) — `src/CashierPos.Desktop`

The cashier screen runs on Windows and keeps selling when the server or the internet is down.

```powershell
# 1. start the server (see above), then in a second terminal:
dotnet run --project src/CashierPos.Desktop
```

1. **Terminal setup** (first start): server address (e.g. `https://localhost:7150`), a **unique terminal code per till** (e.g. `D01`, `D02`),
   and optional receipt / kitchen printer names exactly as Windows shows them (empty = default printer).
2. **Sign in** with a server user. The first sign-in of each user on a till must be online; after that the till can sign them in offline.
3. **Shift tab → Open shift** with the opening cash. Selling needs an open shift.
4. **Sales tab:**
   - Scan with any USB/keyboard barcode scanner (the barcode box always has focus), or tap product tiles, search, filter by category.
     Scale labels (prefix 21 weight / 22 price) add weighed items automatically.
   - Quantity, notes/modifiers, invoice discount % (manager PIN above the limit — works offline), coupon, customer.
   - **Pay** opens split payment (cash / card / wallet, quick cash buttons, change) and prints the receipt.
   - Restaurant / café (profile `Restaurant` or feature `tables`): **Sale / Dine-in / Takeaway** buttons, table map and open orders.
     - Dine-in: tap a free table → add items → **Send to kitchen** (prints a kitchen ticket; more rounds allowed) → **Pay** at the end; the table is freed.
     - Takeaway: add items → **Pay & send to kitchen** (receipt with the order number, ticket to the kitchen) → **Ready** → **Handed over**.
     - Tap a table or an open order to reopen it; switch dine-in ⇄ takeaway before payment.
5. **Invoices tab:** everything sold on this till with its sync state, and reprint.
6. **Shift tab → Close shift** with the counted cash prints the Z report.

**How offline works:** the till keeps its own SQLite database at `%LOCALAPPDATA%\CashierPos\terminal.db` with a copy of the catalog
(products, barcodes, prices, promotions, tables, manager PINs). Every sale is saved there first with an invoice number like `D01-000123`,
and an outbox entry. Every 30 s the till uploads pending shifts and invoices to `POST /api/sync/upload` (idempotent) and every 5 minutes
downloads the catalog from `GET /api/sync/catalog`. The top bar shows Online/Offline and how many items wait to sync.
The server applies the stock movements when the invoices arrive.

Notes:
- Restaurant orders live on the till until they are paid (single-till cafés); the paid invoice syncs like any sale.
- Returns are done online (API / back office) in this version.
- Receipts print through the Windows driver of the printer (80 mm paper), right-to-left in Arabic.
- Language: Arabic ⇄ English button on every screen; the whole window flips to right-to-left.

## Next steps (roadmap)

1. Returns and price checks on the desktop till; shared restaurant orders between several tills and a kitchen screen.
2. Blazor back-office web app on top of this API.
3. ESC/POS receipt printing, cash drawer kick, customer display.
4. Purchase orders & suppliers, stock transfers between branches, customers & loyalty points.
5. E-invoicing / e-receipt integration for your country, installments and delivery scheduling.
