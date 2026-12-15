using CashierPos.Application.Abstractions;
using CashierPos.Application.Contracts;
using CashierPos.Application.Inventory;
using CashierPos.Application.Pricing;
using CashierPos.Domain.Barcodes;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Sales;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Application.Sales;

/// <summary>
/// Turns a cart into a saved invoice in one transaction: prices, promotions, manual discount (with manager PIN
/// above the cashier limit), tax, payments, invoice number, stock movements and audit.
/// </summary>
public sealed class CheckoutService(
    IPosDbContext db,
    ICurrentUser user,
    IInvoiceNumberGenerator numbers,
    IPasswordHashing hashing,
    TimeProvider clock)
{
    internal sealed record DraftLine(Product Product, decimal Quantity, decimal UnitPrice, string? Barcode, string? Note, string? SerialNumber);

    internal sealed record InvoiceDraft(
        OrderType OrderType,
        IReadOnlyList<DraftLine> Lines,
        IReadOnlyList<PaymentRequest>? Payments,
        decimal ManualDiscountPercent,
        string? CouponCode,
        string? ManagerPin,
        string? CustomerName,
        string? CustomerPhone,
        Guid? RestaurantOrderId = null,
        string? TableNumber = null,
        int? OrderNumber = null);

    public async Task<InvoiceDto> CheckoutAsync(CheckoutRequest request, CancellationToken ct)
    {
        if (request.Lines is not { Count: > 0 }) throw new DomainException(ErrorCodes.EmptyCart);
        var settings = await db.GetSettingsAsync(ct);

        var lines = new List<DraftLine>(request.Lines.Count);
        foreach (var line in request.Lines)
            lines.Add(await ResolveLineAsync(line, settings, ct));

        var draft = new InvoiceDraft(OrderType.Retail, lines, request.Payments, request.ManualDiscountPercent,
            request.CouponCode, request.ManagerPin, request.CustomerName, request.CustomerPhone);
        return await CreateInvoiceAsync(draft, onCreated: null, ct);
    }

    /// <param name="onCreated">Runs inside the transaction before saving, e.g. to mark a restaurant order paid.</param>
    internal async Task<InvoiceDto> CreateInvoiceAsync(InvoiceDraft draft, Action<Invoice>? onCreated, CancellationToken ct)
    {
        if (draft.Lines.Count == 0) throw new DomainException(ErrorCodes.EmptyCart);
        if (draft.ManualDiscountPercent is < 0 or > 100) throw new DomainException(ErrorCodes.InvalidDiscount);

        var settings = await db.GetSettingsAsync(ct);
        var shift = await RequireOpenShiftAsync(ct);
        var now = clock.GetUtcNow();

        // 1. Promotions
        var promotions = await db.Promotions.Where(p => p.IsActive).ToListAsync(ct);
        var cart = draft.Lines.Select((l, i) => new CartLine(i, l.Product.Id, l.Product.CategoryId, l.Quantity, l.UnitPrice)).ToList();
        var discounts = DiscountEngine.Calculate(cart, promotions, clock.GetLocalNow(), draft.CouponCode);

        // 2. Manual discount above the cashier's limit needs a manager PIN
        string? approvedBy = null;
        if (draft.ManualDiscountPercent > settings.MaxCashierDiscountPercent && !user.HasPermission(Permissions.DiscountOverride))
            approvedBy = await VerifyManagerPinAsync(draft.ManagerPin, ct)
                         ?? throw new DomainException(ErrorCodes.ManagerApprovalRequired);

        // 3. Totals and tax
        var priced = draft.Lines.Select((l, i) => new PricedLine(i, l.Quantity, l.UnitPrice, l.Product.TaxRate)).ToList();
        var totals = InvoiceCalculator.Calculate(priced, discounts, draft.ManualDiscountPercent, settings.PricesIncludeTax, vatFromNet: settings.ZatcaEnabled);

        // 4. Payments: split payments allowed, change only from cash
        var payments = draft.Payments ?? [];
        if (payments.Any(p => p.Amount <= 0)) throw new DomainException(ErrorCodes.InvalidAmount);
        var paid = payments.Sum(p => p.Amount);
        if (paid < totals.Total) throw new DomainException(ErrorCodes.PaymentInsufficient, totals.Total, paid);
        if (payments.Where(p => p.Method != PaymentMethod.Cash).Sum(p => p.Amount) > totals.Total)
            throw new DomainException(ErrorCodes.NonCashOverpayment);

        // 5. Save everything atomically
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var invoice = new Invoice
        {
            Number = await numbers.NextAsync(user.TerminalCode, ct),
            TerminalCode = user.TerminalCode,
            ShiftId = shift.Id,
            CashierId = user.UserId,
            CashierName = user.UserName,
            IssuedAt = now,
            OrderType = draft.OrderType,
            RestaurantOrderId = draft.RestaurantOrderId,
            TableNumber = draft.TableNumber,
            OrderNumber = draft.OrderNumber,
            CustomerName = draft.CustomerName,
            CustomerPhone = draft.CustomerPhone,
            Subtotal = totals.Subtotal,
            DiscountTotal = totals.DiscountTotal,
            TaxTotal = totals.TaxTotal,
            Total = totals.Total,
            Paid = paid,
            Change = paid - totals.Total,
            ManualDiscountPercent = draft.ManualDiscountPercent,
            ApprovedBy = approvedBy,
            AppliedPromotions = [.. discounts.AppliedPromotions],
        };

        for (var i = 0; i < draft.Lines.Count; i++)
        {
            var line = draft.Lines[i];
            var calc = totals.Lines[i];
            invoice.Lines.Add(new InvoiceLine
            {
                InvoiceId = invoice.Id,
                ProductId = line.Product.Id,
                ProductName = line.Product.DisplayName(user.Culture),
                Barcode = line.Barcode,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                UnitCost = line.Product.Cost,
                Discount = calc.Discount,
                TaxRate = line.Product.TaxRate,
                TaxAmount = calc.TaxAmount,
                LineTotal = calc.NetTotal,
                Note = line.Note,
                SerialNumber = line.SerialNumber,
            });
        }

        foreach (var p in payments)
            invoice.Payments.Add(new Payment { InvoiceId = invoice.Id, Method = p.Method, Amount = p.Amount, Reference = p.Reference });

        db.Invoices.Add(invoice);

        var warehouse = await StockLedger.DefaultWarehouseAsync(db, ct);
        foreach (var line in draft.Lines)
            await StockLedger.DeductForSaleAsync(db, line.Product, line.Quantity, warehouse.Id, invoice.Number,
                user.UserId, settings.AllowNegativeStock, line.SerialNumber, ct);

        if (approvedBy is not null)
            db.AddAudit(user, "discount.override", nameof(Invoice), invoice.Id, $"{draft.ManualDiscountPercent}% approved by {approvedBy}");

        onCreated?.Invoke(invoice);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return invoice.ToDto();
    }

    public async Task<InvoiceDto> ReturnAsync(Guid invoiceId, ReturnRequest request, CancellationToken ct)
    {
        if (request.Lines is not { Count: > 0 }) throw new DomainException(ErrorCodes.EmptyCart);

        var original = await db.Invoices.Include(i => i.Lines)
                           .FirstOrDefaultAsync(i => i.Id == invoiceId && !i.IsReturn, ct)
                       ?? throw new DomainException(ErrorCodes.NotFound, invoiceId);
        var shift = await RequireOpenShiftAsync(ct);
        var productIds = original.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var withRecipe = await db.RecipeItems.Where(r => productIds.Contains(r.ProductId)).Select(r => r.ProductId).Distinct().ToListAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var refund = new Invoice
        {
            Number = await numbers.NextAsync(user.TerminalCode, ct),
            TerminalCode = user.TerminalCode,
            ShiftId = shift.Id,
            CashierId = user.UserId,
            CashierName = user.UserName,
            IssuedAt = clock.GetUtcNow(),
            OrderType = original.OrderType,
            TableNumber = original.TableNumber,
            OrderNumber = original.OrderNumber,
            CustomerName = original.CustomerName,
            CustomerPhone = original.CustomerPhone,
            IsReturn = true,
            OriginalInvoiceId = original.Id,
            OriginalInvoiceNumber = original.Number,
        };

        var warehouse = await StockLedger.DefaultWarehouseAsync(db, ct);
        foreach (var r in request.Lines)
        {
            var line = original.Lines.FirstOrDefault(l => l.Id == r.InvoiceLineId)
                       ?? throw new DomainException(ErrorCodes.NotFound, r.InvoiceLineId);
            if (r.Quantity <= 0 || line.ReturnedQuantity + r.Quantity > line.Quantity)
                throw new DomainException(ErrorCodes.ReturnQuantityExceeded, line.ProductName);

            var ratio = r.Quantity / line.Quantity;
            refund.Lines.Add(new InvoiceLine
            {
                InvoiceId = refund.Id,
                ProductId = line.ProductId,
                ProductName = line.ProductName,
                Quantity = -r.Quantity,
                UnitPrice = line.UnitPrice,
                UnitCost = line.UnitCost,
                Discount = -Money.Round(line.Discount * ratio),
                TaxRate = line.TaxRate,
                TaxAmount = -Money.Round(line.TaxAmount * ratio),
                LineTotal = -Money.Round(line.LineTotal * ratio),
                SerialNumber = line.SerialNumber,
            });
            line.ReturnedQuantity += r.Quantity;

            if (products.TryGetValue(line.ProductId, out var product) && product.TrackStock && !withRecipe.Contains(product.Id))
                await StockLedger.ApplyAsync(db, product.Id, warehouse.Id, r.Quantity, StockMovementType.Return,
                    refund.Number, user.UserId, allowNegative: true, product.Name, request.Reason,
                    serialNumber: line.SerialNumber, ct: ct);
        }

        refund.Subtotal = refund.Lines.Sum(l => Money.Round(l.Quantity * l.UnitPrice));
        refund.DiscountTotal = refund.Lines.Sum(l => l.Discount);
        refund.TaxTotal = refund.Lines.Sum(l => l.TaxAmount);
        refund.Total = refund.Lines.Sum(l => l.LineTotal);
        refund.Paid = refund.Total;
        refund.Payments.Add(new Payment { InvoiceId = refund.Id, Method = request.RefundMethod, Amount = refund.Total });

        original.Status = original.Lines.All(l => l.ReturnedQuantity >= l.Quantity)
            ? InvoiceStatus.Returned
            : InvoiceStatus.PartiallyReturned;

        db.Invoices.Add(refund);
        db.AddAudit(user, "sales.return", nameof(Invoice), original.Id, $"{refund.Number}: {request.Reason}");

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return refund.ToDto();
    }

    private async Task<DraftLine> ResolveLineAsync(CheckoutLineRequest line, StoreSettings settings, CancellationToken ct)
    {
        Product? product = null;
        var quantity = line.Quantity;
        var barcode = line.Barcode?.Trim();

        if (line.ProductId is { } id)
        {
            product = await db.Products.FirstOrDefaultAsync(p => p.Id == id, ct);
        }
        else if (!string.IsNullOrEmpty(barcode))
        {
            if (ScaleBarcode.TryParse(barcode, settings.ScaleWeightPrefix, settings.ScalePricePrefix, out var scale) && scale is not null)
            {
                product = await db.Products.FirstOrDefaultAsync(p => p.ScaleCode == scale.ItemCode, ct);
                if (product is not null)
                    quantity = scale.WeightKg
                               ?? (product.Price > 0 ? Math.Round(scale.Price!.Value / product.Price, 3) : 0m);
            }
            product ??= await db.Products.FirstOrDefaultAsync(p => p.Barcodes.Any(b => b.Code == barcode), ct);
        }

        if (product is null) throw new DomainException(ErrorCodes.ProductNotFound, barcode ?? line.ProductId?.ToString() ?? "");
        if (!product.IsActive) throw new DomainException(ErrorCodes.ProductInactive, product.Name);
        if (quantity <= 0) throw new DomainException(ErrorCodes.InvalidQuantity);

        return new DraftLine(product, quantity, product.Price, barcode, line.Note, line.SerialNumber);
    }

    internal async Task<Shift> RequireOpenShiftAsync(CancellationToken ct) =>
        await db.Shifts.FirstOrDefaultAsync(s => s.UserId == user.UserId && s.TerminalCode == user.TerminalCode && s.ClosedAt == null, ct)
        ?? throw new DomainException(ErrorCodes.ShiftNotOpen);

    private async Task<string?> VerifyManagerPinAsync(string? pin, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(pin)) return null;
        var managers = await db.Users.Include(u => u.Role)
            .Where(u => u.IsActive && u.PinHash != null)
            .ToListAsync(ct);
        return managers.FirstOrDefault(u =>
                u.Role is not null &&
                u.Role.Permissions.Contains(Permissions.DiscountOverride) &&
                hashing.Verify(u.PinHash!, pin))
            ?.UserName;
    }
}
