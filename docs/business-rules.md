# Business Rules

## Pricing & VAT

- **Net-first** calculation. Line total = `qty * unitNet - lineDiscount`. VAT applied once on the subtotal per rate bucket. Rounding at totals only.
- Invoice discount applied **after** line discounts, allocated pro-rata to lines (so VAT buckets stay correct).
- Manager PIN required for discount above cashier's limit. Works offline — the cached PIN is in the till's users mirror.
- Change is only given from the cash tender, never from card/wallet.

## Invoices

- One transaction per sale. Never edited. Corrections are return invoices linked to the original.
- Numbering: `{TerminalCode}-{seq:D6}` per terminal. Generated on the till for offline safety.
- Reprint supported anytime; never regenerate numbers.

## Returns

- Must reference an original invoice.
- Cannot return more than the original qty net of previous returns.
- Price adjustments use a debit note (ZATCA type 383) not a return.

## Permissions

- `Owner > Manager > Cashier > Waiter > Kitchen > StockKeeper`.
- 15 fine-grained flags (`UserPermissions` enum). Role is just a pre-made bundle.
- Every override / return / price change / shift close is written to `AuditEntry`.

## Restaurant (profile `Restaurant`)

- **Dine-in:** table → add items → send to kitchen (ticket) → more rounds allowed → pay at end (split OK) → table freed.
- **Takeaway:** items → **pay first** → kitchen ticket with `#NN` → ready call → handed over.
- Type (dine-in ↔ takeaway) can switch before payment, not after.
- Recipes deduct ingredient stock when the order is paid, not when sent to kitchen.

## Egypt mode (default)

- No e-invoicing. VAT 14% typical, configurable per product.

## Saudi mode (`Settings.ZatcaEnabled=true`)

- Standard-rated VAT **must** be 0, 5, or 15 (BR-KSA-84). Enforced on product write and settings PUT.
- Each till is a separate device with its own CSID. Never share a CSID between tills.
- Every sale signs locally with the terminal certificate. If the private key doesn't match the installed cert, signing throws and the sale is blocked (`ZatcaSignature.Generate` verifies after signing).
- Hash chain: each invoice's PIH = hash of the previous signed invoice; break = rejection.
- QR has 9 tags (seller, VAT number, timestamp, totals, VAT total, signed-XML hash, public key, signature).
- Simplified invoice types (`TypeCode`): 388 = invoice, 381 = credit note, 383 = debit note.
- `IsSimplified` covers simplified invoice + simplified credit note + simplified debit note.
- Sandbox OTP is `123345`. Sandbox does NOT verify signature or signed-properties digest — use the simulation platform or the SDK for real verification.
- The sandbox's "production CSID" is a fixed sample unrelated to the key, so onboarding picks the signing cert that actually matches the private key (compliance in sandbox, production elsewhere).

## Offline rules

- Sales must never fail because the server is down.
- First sign-in on a till must be online (fetches the user's hash). After that, offline sign-in is allowed.
- Shifts live on the till until closed, then upload to the server.
- Restaurant orders live on the till until paid (single-till cafés in this version).
