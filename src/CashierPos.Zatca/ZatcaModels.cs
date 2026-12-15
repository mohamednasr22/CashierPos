using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CashierPos.Domain.EInvoicing;

namespace CashierPos.Zatca;

public static class ZatcaConstants
{
    /// <summary>
    /// PIH of a terminal's very first invoice, fixed by ZATCA: base64 of the hex SHA-256 of "0".
    /// </summary>
    public const string InitialPreviousHash = "NWZlY2ViNjZmZmM4NmYzOGQ5NTI3ODZjNmQ2OTZjNzljMmRiYzIzOWRkNGU5MWI0NjcyOWQ3M2EyN2ZiNTdlOQ==";

    /// <summary>Invoice dates and times are written in Saudi time (UTC+3, no daylight saving).</summary>
    public static readonly TimeSpan SaudiOffset = TimeSpan.FromHours(3);

    public const string Currency = "SAR";
}

/// <summary>One invoice line in tax terms. <see cref="NetAmount"/> excludes VAT; amounts are already rounded to 2 decimals.</summary>
public sealed record ZatcaLine(string Name, decimal Quantity, string Unit, decimal NetAmount, decimal TaxRate, decimal TaxAmount);

/// <summary>Everything ZATCA needs from one sale or return.</summary>
public sealed record ZatcaDocument(
    string Number,
    Guid Uuid,
    long Counter,
    string PreviousHash,
    DateTimeOffset IssuedAt,
    EInvoiceKind Kind,
    IReadOnlyList<ZatcaLine> Lines,
    string PaymentMeansCode,
    string? OriginalInvoiceNumber = null,
    string? ReturnReason = null)
{
    public bool IsCreditNote => Kind is EInvoiceKind.SimplifiedCreditNote or EInvoiceKind.StandardCreditNote;
    public bool IsDebitNote => Kind is EInvoiceKind.SimplifiedDebitNote or EInvoiceKind.StandardDebitNote;
    /// <summary>Credit and debit notes refer to an original invoice and must give a reason.</summary>
    public bool IsNote => IsCreditNote || IsDebitNote;
    public bool IsSimplified => Kind is EInvoiceKind.SimplifiedInvoice or EInvoiceKind.SimplifiedCreditNote or EInvoiceKind.SimplifiedDebitNote;

    /// <summary>UNTDID 1001: 388 tax invoice, 381 credit note, 383 debit note.</summary>
    public string TypeCode => IsCreditNote ? "381" : IsDebitNote ? "383" : "388";

    public decimal NetTotal => Lines.Sum(l => l.NetAmount);
    /// <summary>VAT per rate = round(Σ net × rate) (BR-S-09), summed (BR-CO-14). Not the sum of line VAT.</summary>
    public decimal TaxTotal => TaxByRate.Sum(t => t.Tax);
    public decimal Total => NetTotal + TaxTotal;

    public IEnumerable<(decimal Rate, decimal Taxable, decimal Tax)> TaxByRate =>
        Lines.GroupBy(l => l.TaxRate).OrderByDescending(g => g.Key).Select(g =>
        {
            var taxable = g.Sum(l => l.NetAmount);
            return (g.Key, taxable, Math.Round(taxable * g.Key / 100m, 2, MidpointRounding.AwayFromZero));
        });

    /// <summary>Issue time in Saudi time, to the second.</summary>
    public DateTime LocalIssueTime
    {
        get
        {
            var local = IssuedAt.ToOffset(ZatcaConstants.SaudiOffset).DateTime;
            return new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, local.Second);
        }
    }
}

/// <summary>The terminal's ZATCA cryptographic stamp: its private key and the certificate (CSID) ZATCA issued for it.</summary>
public sealed class ZatcaSigningKey(ECDsa privateKey, X509Certificate2 certificate) : IDisposable
{
    public ECDsa PrivateKey { get; } = privateKey;
    public X509Certificate2 Certificate { get; } = certificate;

    public void Dispose()
    {
        PrivateKey.Dispose();
        Certificate.Dispose();
    }
}

/// <summary>The issued e-invoice: final XML, its hash (the next invoice's PIH) and the QR text for the receipt.</summary>
public sealed record ZatcaResult(string Xml, string Hash, string Qr, bool Signed);
