# CashierPos.Api — Agent Guide

ASP.NET Core 11 minimal APIs, JWT auth, EF Core on SQL Server. Depends on `Application`, `Infrastructure`, `Domain`.

## Layout

- `Endpoints/` — minimal API groups (AdminEndpoints, CatalogEndpoints, SalesEndpoints, SyncEndpoints, ...). Each group registers via an extension method on `IEndpointRouteBuilder`.
- `Resources/SharedResource.resx` + `.ar.resx` — all user-facing text. Keys are referenced via `IStringLocalizer<SharedResource>`.
- `Program.cs` — DI, auth, localization pipeline.
- `appsettings.json` — connection string `ConnectionStrings:Pos`; `Jwt:Key` lives in user-secrets.

## Rules

- All responses that include user-visible messages must localize via `SharedResource`. Do not hardcode Arabic/English strings in endpoints.
- Permission check pattern: `[Authorize]` + `.RequireAuthorization("policy-name")`. Policies in `Program.cs` map to `UserPermissions` flags from Domain.
- EF Core: inject `PosDbContext`. Use `AsNoTracking()` for reads. Writes go through Application services (`CheckoutService`, `SyncService`, ...).
- Validation errors throw domain exceptions (e.g. `EInvoicingInvalid`) which the global handler maps to `ProblemDetails` with localized `title`.
- When Saudi mode is on, product VAT rates are validated on write by `EnsureZatcaRate(settings, product)` in `CatalogEndpoints`. Settings PUT also blocks switching to Saudi mode while products have disallowed rates.
- Invoice numbering: per terminal, atomic increment in `Infrastructure` — do not generate numbers in endpoints.

## When adding an endpoint

1. Add the handler to the right `*Endpoints.cs` group.
2. If it needs a new permission, add a flag in `Domain/Common.cs` (UserPermissions enum) and a policy in `Program.cs`.
3. Add any new strings to both resx files.
4. Add a pricing / VAT test in `tests/CashierPos.Tests` if it affects totals.

## See also

- Endpoint ↔ sync contract → [../../docs/api-integration.md](../../docs/api-integration.md)
- DB schema → [../../docs/database.md](../../docs/database.md)
