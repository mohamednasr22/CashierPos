using System.Text.RegularExpressions;
using CashierPos.Domain.EInvoicing;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Sales;

namespace CashierPos.Zatca;

public static partial class ZatcaMapping
{
    /// <summary>
    /// Turns a till invoice into ZATCA terms. Line totals include VAT; the net amount is the line total minus its VAT,
    /// so the XML adds up to exactly what the customer paid.
    /// </summary>
    public static ZatcaDocument ToDocument(Invoice invoice, Guid uuid, long counter, string previousHash, Func<Guid, string>? unitOf = null)
    {
        var kind = invoice.IsReturn ? EInvoiceKind.SimplifiedCreditNote : EInvoiceKind.SimplifiedInvoice;
        var lines = invoice.Lines.Select(l => new ZatcaLine(
            l.ProductName,
            l.Quantity,
            unitOf?.Invoke(l.ProductId) ?? "pcs",
            Math.Abs(l.LineTotal) - Math.Abs(l.TaxAmount),
            l.TaxRate,
            Math.Abs(l.TaxAmount))).ToList();

        return new ZatcaDocument(
            invoice.Number, uuid, counter, previousHash, invoice.IssuedAt, kind, lines,
            PaymentMeansCode(invoice.Payments.OrderByDescending(p => Math.Abs(p.Amount)).FirstOrDefault()?.Method),
            invoice.OriginalInvoiceNumber,
            invoice.IsReturn ? "Return of goods" : null);
    }

    /// <summary>UN/EDIFACT 4461: 10 cash, 48 bank card, 1 anything else (wallet, store credit).</summary>
    public static string PaymentMeansCode(PaymentMethod? method) => method switch
    {
        PaymentMethod.Cash => "10",
        PaymentMethod.Card => "48",
        _ => "1",
    };

    /// <summary>VAT rates ZATCA accepts: 15% and 5% (standard rated, BR-KSA-84) and 0% (zero-rated, exempt or out of scope).</summary>
    public static bool IsAllowedRate(decimal rate) => rate is 0m or 5m or 15m;

    /// <summary>Checks the seller data ZATCA rejects invoices without. Returns the problems as short English messages.</summary>
    public static IReadOnlyList<string> Validate(EInvoicingSettings s)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(s.SellerName)) errors.Add("Seller name is required.");
        if (!VatNumberPattern().IsMatch(s.VatNumber ?? "")) errors.Add("VAT number must be 15 digits starting and ending with 3.");
        if (string.IsNullOrWhiteSpace(s.CrNumber)) errors.Add("Commercial registration number is required.");
        if (string.IsNullOrWhiteSpace(s.Street)) errors.Add("Street is required.");
        if (!FourDigits().IsMatch(s.BuildingNumber ?? "")) errors.Add("Building number must be 4 digits.");
        if (string.IsNullOrWhiteSpace(s.District)) errors.Add("District is required.");
        if (string.IsNullOrWhiteSpace(s.City)) errors.Add("City is required.");
        if (!FiveDigits().IsMatch(s.PostalCode ?? "")) errors.Add("Postal code must be 5 digits.");
        return errors;
    }

    [GeneratedRegex(@"^3\d{13}3$")]
    private static partial Regex VatNumberPattern();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex FourDigits();

    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex FiveDigits();
}
