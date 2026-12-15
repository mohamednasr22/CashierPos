# CashierPos — Agent Guide

A .NET 11 POS system with two parts: ASP.NET Core API (SQL Server) + WPF offline-first till (SQLite). Supports Egypt (default) and Saudi (ZATCA e-invoicing).

## Where to look

- Project structure, layers → [docs/system-overview.md](docs/system-overview.md)
- API / backend conventions → [src/CashierPos.Api/AGENTS.md](src/CashierPos.Api/AGENTS.md)
- Desktop / till conventions → [src/CashierPos.Desktop/AGENTS.md](src/CashierPos.Desktop/AGENTS.md)
- Architecture decisions → [docs/architecture.md](docs/architecture.md)
- DB schema (SQL Server + SQLite) → [docs/database.md](docs/database.md)
- Business rules (pricing, VAT, offline, ZATCA) → [docs/business-rules.md](docs/business-rules.md)
- Desktop ↔ API sync + ZATCA flow → [docs/api-integration.md](docs/api-integration.md)
- WPF views & VMs → [docs/components.md](docs/components.md)

## Global rules

- .NET 11, central package versions in [Directory.Packages.props](Directory.Packages.props). Do not add `Version=` on PackageReference.
- EF Core uses `EnsureCreated` + idempotent schema upgrade scripts, not migrations. See [src/CashierPos.Infrastructure/Persistence/](src/CashierPos.Infrastructure/Persistence/) and [src/CashierPos.Desktop/Data/LocalDbContext.cs](src/CashierPos.Desktop/Data/LocalDbContext.cs).
- Localization: Arabic default + English. Add keys to both `SharedResource.resx` and `SharedResource.ar.resx` (API) or `Loc.cs` (Desktop).
- Prices and VAT: net-first calculation (`InvoiceCalculator`); allowed VAT rates in Saudi mode are 0, 5, 15 only.
- Invoice numbers are per terminal (`D01-000123`); never edit an invoice — correct with a return.
- Secrets never go in appsettings. Use `dotnet user-secrets` or env vars (`Jwt__Key`).
- ZATCA integration lives entirely in [src/CashierPos.Zatca/](src/CashierPos.Zatca/); offline-signing is in Desktop; registration UI in `ZatcaView`.

## Quick commands

```powershell
dotnet build
dotnet test                                                    # all offline tests
$env:ZATCA_SANDBOX=1; dotnet test                              # includes ZATCA sandbox tests
dotnet run --project src/CashierPos.Api --launch-profile https
dotnet run --project src/CashierPos.Desktop
```

Local dev DB: SQL Server `.\SQLEXPRESS` (see memory). Till DB: `%LOCALAPPDATA%\CashierPos\terminal.db`.
