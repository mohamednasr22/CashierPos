namespace CashierPos.Domain.EInvoicing;

/// <summary>
/// The seller's tax identity for government e-invoicing. Stored on <see cref="Settings.StoreSettings"/> and synced to every till.
/// Only Saudi Arabia (ZATCA / Fatoora) is supported so far.
/// </summary>
public sealed class EInvoicingSettings
{
    /// <summary>"SA" switches ZATCA e-invoicing on. Empty = off.</summary>
    public string Country { get; set; } = "";

    /// <summary>Registered legal name, as on the VAT certificate (usually Arabic).</summary>
    public string SellerName { get; set; } = "";

    /// <summary>15-digit VAT registration number; starts and ends with 3.</summary>
    public string VatNumber { get; set; } = "";

    /// <summary>Commercial registration number (CRN).</summary>
    public string CrNumber { get; set; } = "";

    public string Street { get; set; } = "";
    /// <summary>4 digits (Saudi national address).</summary>
    public string BuildingNumber { get; set; } = "";
    public string District { get; set; } = "";
    public string City { get; set; } = "";
    /// <summary>5 digits.</summary>
    public string PostalCode { get; set; } = "";

    public bool IsSaudi => string.Equals(Country, "SA", StringComparison.OrdinalIgnoreCase);
}

public enum EInvoiceKind
{
    SimplifiedInvoice = 0,
    SimplifiedCreditNote = 1,
    StandardInvoice = 2,
    StandardCreditNote = 3,
    SimplifiedDebitNote = 4,
    StandardDebitNote = 5,
}

public enum EInvoiceStatus
{
    /// <summary>Built and chained but not signed: the terminal has no ZATCA certificate yet (Phase 1 QR only).</summary>
    NotSigned = 0,
    /// <summary>Signed; waiting to be reported to ZATCA.</summary>
    Pending = 1,
    Reported = 2,
    ReportedWithWarnings = 3,
    Cleared = 4,
    Rejected = 5,
}

/// <summary>
/// The e-invoice for one <see cref="Sales.Invoice"/>: the UBL XML exactly as issued, its hash, its place in the terminal's
/// hash chain (counter + previous hash) and the QR printed on the receipt. Written in the same transaction as the invoice
/// and never changed afterwards except for the reporting status.
/// </summary>
public sealed class EInvoiceDocument
{
    public Guid InvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = "";
    public string TerminalCode { get; set; } = "";
    public Guid Uuid { get; set; }
    /// <summary>Invoice counter value (ICV): 1, 2, 3… per terminal, with no gaps.</summary>
    public long Counter { get; set; }
    /// <summary>Hash of the terminal's previous e-invoice (PIH).</summary>
    public string PreviousHash { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Qr { get; set; } = "";
    public string Xml { get; set; } = "";
    public bool Signed { get; set; }
    public EInvoiceKind Kind { get; set; }
    public EInvoiceStatus Status { get; set; }
    /// <summary>Errors and warnings returned by the tax authority.</summary>
    public string? Messages { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SubmittedAt { get; set; }
}
