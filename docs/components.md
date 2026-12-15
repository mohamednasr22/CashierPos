# WPF Views & VMs

MVVM. Shell hosts a VM via `ContentControl` with a `DataTemplate` per VM type.

## Shell

- `Views/ShellView.xaml` — top bar (online/offline, pending, language, nav buttons) + content area + status.
- `MainViewModels.cs` — `MainViewModel` owns all sub-VMs: `Sales`, `Invoices`, `Shift`, `Products`, `Zatca`. Exposes `ShowSalesCommand`, `ShowZatcaCommand`, `CanManageZatca` (= `ZatcaEnabled && SettingsManage`).

## Screens

| View | VM | Purpose |
|---|---|---|
| `SalesView` | `SalesViewModel` | Barcode scan, product tiles, cart, discount, split payment, print. Scale labels (21/22) auto-add weighed items. |
| `InvoicesView` | `InvoicesViewModel` | All sales on this till, sync state, reprint. |
| `ShiftView` | `ShiftViewModel` | Open shift (cash start), Close shift (count + Z report). |
| `ProductsView` | `ProductsViewModel` | List + create/edit products (goes through API). Shown when the user has catalog permission. |
| `ZatcaView` | `ZatcaViewModel` | Pick env, enter OTP + branch name, register. Shows status "registered as {CN}, {env}, valid until {date}". Progress text during onboarding. |

## Patterns

- VMs inherit `ObservableObject` (CommunityToolkit.Mvvm).
- Commands via `[RelayCommand]` or hand-written `IRelayCommand`.
- Async work on `Task.Run` with progress reported via observable property; the VM does not touch UI elements.
- Error messages come from `Loc.*`, never hardcoded.
- Confirms (replace registration, go to production) via `MessageBox.Show` — wrap in a service if we want to mock in tests.

## When adding a top-level screen

1. `Views/FooView.xaml` + `.xaml.cs` (set `DataContext` to the VM in constructor).
2. `ViewModels/FooViewModel.cs`.
3. Register in DI (`AppServices`).
4. In `ShellView.xaml`: add `<DataTemplate DataType="{x:Type vm:FooViewModel}"><v:FooView/></DataTemplate>` and a nav button bound to `ShowFooCommand`.
5. Expose `Foo` property + `ShowFooCommand` on `MainViewModel`.
6. Add strings to `Loc.cs` (Ar + En).
