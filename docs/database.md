# Database

Two independent stores. No shared schema, mapped manually by `SyncService`.

## Server — SQL Server

`Infrastructure/Persistence/PosDbContext.cs`. Default conn: `Server=.\SQLEXPRESS;Database=CashierPos;Trusted_Connection=True;TrustServerCertificate=True`.

Main aggregates:

- **Catalog:** `Product`, `ProductVariant`, `Barcode`, `Category`, `Price`.
- **Inventory:** `StockMovement` (source of truth), `Warehouse`, `GoodsReceipt`, `Adjustment`, `Batch`, `SerialNumber`.
- **Sales:** `Invoice` (header), `InvoiceLine`, `Payment`, `Return`. Invoice numbers `{Terminal}-{seq}`. Invoices are immutable; corrections are return invoices.
- **Shifts:** `Shift` (open/close + Z report), linked to terminal + user.
- **Restaurant:** `RestaurantTable`, `RestaurantOrder` (dine-in + takeaway), `OrderItem` with modifiers.
- **Promotions:** `Promotion` + rules (percent / amount / BXGY / coupon / window).
- **Auth:** `User`, roles are permission-flag bundles; `UserPermissions` enum in `Domain/Common.cs`.
- **Audit:** `AuditEntry` for overrides, returns, price changes, shift closing.
- **Settings:** single row (`Settings` entity in `Domain/Settings.cs`) — market/profile/features, VAT default, ZATCA on/off, business profile.

## Till — SQLite

`Desktop/Data/LocalDbContext.cs` at `%LOCALAPPDATA%\CashierPos\terminal.db`.

- **Catalog mirror:** products, barcodes, prices, promotions, tables — copied from `/api/sync/catalog`.
- **Users mirror (cached PINs / hashed creds):** for offline sign-in after the first online sign-in.
- **Local sales:** `LocalInvoice`, `LocalInvoiceLine`, `LocalPayment` with an `Outbox` row.
- **ZATCA state (as `AppSetting` rows):**
  - `Zatca.Environment` — Sandbox / Simulation / Production.
  - `Zatca.PreviousHash` — PIH (invoice hash chain).
  - `Zatca.CsidToken`, `Zatca.CsidSecret` (DPAPI).
  - `Zatca.ComplianceCsid` (DPAPI, `id\ntoken\nsecret`).
  - `Zatca.RegisteredAt` — ISO timestamp.
  - `Zatca.PrivateKey` — PEM, DPAPI.
- **Shifts:** `LocalShift` with open/close snapshots.

## Schema upgrades

Add columns in `SchemaUpgrade.cs` using `IF COL_LENGTH ...` / `PRAGMA table_info` guards. Never bump `EnsureCreated` into a destructive rebuild.
