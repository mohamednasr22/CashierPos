using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;

namespace CashierPos.Domain.Sales;

/// <summary>
/// Saved automatically when a sale completes and never edited afterwards.
/// Corrections are made with a return invoice (<see cref="IsReturn"/>); the only fields that change on the
/// original are <see cref="Status"/> and each line's <see cref="InvoiceLine.ReturnedQuantity"/>.
/// </summary>
public sealed class Invoice : Entity
{
    public string Number { get; set; } = "";
    public string TerminalCode { get; set; } = "";
    public Guid ShiftId { get; set; }
    public Guid CashierId { get; set; }
    public string CashierName { get; set; } = "";
    public DateTimeOffset IssuedAt { get; set; }

    public OrderType OrderType { get; set; } = OrderType.Retail;
    public Guid? RestaurantOrderId { get; set; }
    public string? TableNumber { get; set; }
    public int? OrderNumber { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Completed;
    public bool IsReturn { get; set; }
    public Guid? OriginalInvoiceId { get; set; }
    public string? OriginalInvoiceNumber { get; set; }

    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public decimal Change { get; set; }
    public decimal ManualDiscountPercent { get; set; }
    public string? ApprovedBy { get; set; }
    public List<string> AppliedPromotions { get; set; } = [];

    public List<InvoiceLine> Lines { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];
}

public sealed class InvoiceLine : Entity
{
    public Guid InvoiceId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public string? Barcode { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public string? Note { get; set; }
    public string? SerialNumber { get; set; }
}

public sealed class Payment : Entity
{
    public Guid InvoiceId { get; set; }
    public PaymentMethod Method { get; set; }
    /// <summary>Negative for refunds.</summary>
    public decimal Amount { get; set; }
    public string? Reference { get; set; }
}

/// <summary>Per-terminal counter so offline terminals never issue the same invoice number.</summary>
public sealed class InvoiceSequence
{
    public string TerminalCode { get; set; } = "";
    public long LastNumber { get; set; }
}

public sealed class Shift : Entity
{
    public Guid UserId { get; set; }
    public string UserName { get; set; } = "";
    public string TerminalCode { get; set; } = "";
    public DateTimeOffset OpenedAt { get; set; }
    public decimal OpeningCash { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public decimal? ExpectedCash { get; set; }
    public decimal? CountedCash { get; set; }
    public decimal? Difference { get; set; }

    public bool IsOpen => ClosedAt is null;
}
