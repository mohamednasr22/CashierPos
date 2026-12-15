# CashierPos — System Overview

Two apps, one domain model, one offline-first design.

## Projects

| Project | Role |
|---|---|
| `src/CashierPos.Domain` | Entities, enums, value objects, invariants. No external deps. |
| `src/CashierPos.Application` | Services + abstractions: `InvoiceCalculator`, `CheckoutService`, `SyncService`, discount engine, reports. Pure C#, depends on Domain only. |
| `src/CashierPos.Infrastructure` | EF Core 11 + SQL Server (`PosDbContext`), seeding, password/PIN hashing, per-terminal numbering, DI registration. |
| `src/CashierPos.Api` | ASP.NET Core 11 minimal APIs, JWT auth, permission policies, resx localization. |
| `src/CashierPos.Desktop` | WPF till. Local SQLite via `LocalDbContext`. Syncs to the API, prints, signs ZATCA. |
| `src/CashierPos.Zatca` | ZATCA Phase 2 primitives: UBL XML builder, signature, QR, CSR, HTTP client, onboarding. Framework-agnostic. |
| `tests/CashierPos.Tests` | xUnit — pricing, barcodes, ZATCA (sandbox tests gated by `ZATCA_SANDBOX=1`). |

## Data flow — selling

1. Till user taps products / scans barcode.
2. `LocalSales` builds the sale, calls `InvoiceCalculator` for totals (net-first VAT, discounts).
3. Sale saves to local SQLite + outbox; invoice number `D01-000123` is generated locally.
4. If ZATCA enabled: sign locally using the stored certificate, embed signature + QR, update PIH chain.
5. Receipt prints. UI returns in one transaction.
6. `SyncCoordinator` (every 30 s) uploads pending shifts/invoices to `POST /api/sync/upload`; downloads catalog every 5 min from `GET /api/sync/catalog`.
7. API applies stock movements when invoices arrive.

## Data flow — catalog changes

Back office / API-only: products, categories, promotions, settings. Till pulls via `/api/sync/catalog`.

## Market modes

- **Egypt (default):** no e-invoicing, VAT 14% typical.
- **Saudi (ZATCA):** `Settings.ZatcaEnabled=true`. VAT 0 / 5 / 15 only. Each till must register via `ZatcaView`.

## Languages

Arabic (default) and English. API: `SharedResource.resx` / `.ar.resx`. Desktop: `Loc.cs`. Both support `Accept-Language` / culture switch.

## Not yet done

- Server-side reporting of simplified invoices to ZATCA (stage 3).
- B2B clearance.
- Per-product VAT rate UI.
- Returns from the till UI (currently API-only).
