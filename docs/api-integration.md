# Desktop ↔ API Integration (and ZATCA)

## Sync

Base URL from till setup (e.g. `https://localhost:7150`). Auth is JWT; `ApiClient` refreshes before expiry.

| Direction | Endpoint | When |
|---|---|---|
| Up | `POST /api/sync/upload` | Every 30 s if outbox has rows. Idempotent — send includes client-side invoice id. |
| Down | `GET /api/sync/catalog?since={utc}` | Every 5 min. Delta by `UpdatedAt`. |
| Up | `POST /api/shifts` | On shift open/close. |
| Up | `POST /api/invoices/{id}/receipt` | On reprint request only (optional telemetry). |

- Till code example: see `Services/SyncCoordinator.cs` and `Services/ApiClient.cs`.
- Server side: `SyncEndpoints.cs` → `SyncService.UploadAsync` / `CatalogAsync` in Application.

## Auth

- `POST /api/auth/login` with username + password → JWT + refresh. First sign-in per till per user must be online.
- JWT carries user id + permission flags. The till caches a hashed PIN locally for offline sign-in.

## ZATCA flow (Desktop only)

1. **Register (one-off per till):** `ZatcaView` → `ZatcaViewModel.Register`:
   - User picks environment + enters OTP (sandbox: `123345`).
   - `ZatcaOnboarding.RunAsync` creates EC key (secp256k1) + CSR, calls:
     - `POST compliance` → compliance CSID.
     - 3 × `POST compliance/invoices` (standard, credit, debit samples) on a separate counter + chain.
     - `POST production/csids` → production CSID.
   - `Zatca.RegisterAsync` persists key + CSID encrypted via DPAPI (`LocalMachine`).
2. **Sign a sale:** `LocalSales` → `ZatcaMapping` → `ZatcaXml` → `ZatcaSignature.Generate` → embed signature + QR. PIH chain updated via `AppSetting Zatca.PreviousHash`.
3. **Report / clear (stage 3, not implemented yet):** `ZatcaClient.ReportAsync` for simplified, `ClearAsync` for standard.

## ZATCA API endpoints (used from `src/CashierPos.Zatca/ZatcaClient.cs`)

Base: `https://gw-fatoora.zatca.gov.sa/e-invoicing/{developer-portal|simulation|core}/`.

- `POST compliance` — OTP header; body `{csr: base64(PEM)}`.
- `POST compliance/invoices` — compliance check; 3 types.
- `POST production/csids` — body `{compliance_request_id}`.
- `POST invoices/reporting/single` — simplified; `Clearance-Status: 0`.
- `POST invoices/clearance/single` — standard; `Clearance-Status: 1`.
- Auth: `Basic base64(BinarySecurityToken:Secret)`. Headers: `Accept-Version: V2`, `Accept-Language: en`.
- 200 = accepted, 202 = accepted with warnings, 400 = rejected (parsed), any other non-success throws `ZatcaApiException`.

## Error mapping (ZATCA)

- `ZatcaComplianceException` → user-friendly "compliance failed".
- 429 → `Loc.Zatca.Busy` (Cloudflare rate limit).
- 400 → `Loc.Zatca.Rejected`.
- Other `ZatcaApiException` → `Loc.Zatca.ApiFailed`.
- `HttpRequestException` / `TaskCanceledException` → `Loc.Zatca.NoConnection`.
