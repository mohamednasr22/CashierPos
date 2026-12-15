# CashierPos.Desktop — Agent Guide

WPF offline-first till. MVVM, SQLite local store, syncs with the API, prints via Windows print driver, signs ZATCA invoices locally.

## Layout

- `Views/` — XAML shells and screens (ShellView, SalesView, ProductsView, ZatcaView, ...).
- `ViewModels/` — one VM per screen; `MainViewModels.cs` hosts the shared shell VM + sub-VMs. `ZatcaViewModel.cs`, `ProductsViewModel.cs` stand alone.
- `Services/` — `ApiClient`, `AppServices` (DI composition root), `LocalSales`, `SyncCoordinator`, `Zatca.cs` (persisted CSID + DPAPI), `PrintService` lives under `Wpf/`.
- `Data/LocalDbContext.cs` — SQLite DbContext for the till.
- `Localization/Loc.cs` — all Arabic/English strings (bind to `Loc.Key`).

## Rules

- Never block the UI thread. Long work runs on `Task.Run`; VMs raise progress via observable properties.
- All user-visible text goes through `Loc.*`. Add both Arabic and English values.
- Secrets on disk (CSID token, secret, private key) are DPAPI-protected (`Zatca.Protect` / `Unprotect`, `LocalMachine` scope).
- SQLite schema is upgraded idempotently at startup (`SchemaUpgrade.cs`). Do not write EF migrations.
- Invoice numbers are generated locally as `{TerminalCode}-{seq:D6}`. Every sale is persisted and queued in the outbox before the UI returns.
- Every sale with ZATCA enabled signs locally using the stored certificate; if the installed cert doesn't match the private key, signing throws and the sale is blocked.
- Offline-first: sync is best-effort. The top bar shows Online/Offline and the pending-queue count. API failures must not break the sale flow.

## When adding a screen

1. Add a XAML view + code-behind in `Views/`.
2. Add a VM (bind `DataContext` to it) under `ViewModels/`.
3. Register DataTemplate for the VM in `ShellView.xaml` + nav button if top-level.
4. Add all strings to `Loc.cs` (both languages).
5. If it reads/writes the local DB, extend `LocalDbContext` and `SchemaUpgrade`.

## See also

- Sync + ZATCA flow → [../../docs/api-integration.md](../../docs/api-integration.md)
- WPF views summary → [../../docs/components.md](../../docs/components.md)
