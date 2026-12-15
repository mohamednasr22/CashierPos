using System.Globalization;
using System.Security;
using System.Text;
using CashierPos.Domain.EInvoicing;

namespace CashierPos.Zatca;

/// <summary>
/// Writes the UBL 2.1 invoice XML in the layout ZATCA expects (KSA profile). The text is produced directly, with fixed
/// indentation, because the invoice hash covers the whitespace too: the hash, the signature and the stored XML must all
/// come from exactly the same characters.
/// </summary>
public static class ZatcaXml
{
    public const string UblNs = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public const string CacNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public const string CbcNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public const string ExtNs = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";

    public static string Amount(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    public static string Timestamp(ZatcaDocument doc) => doc.LocalIssueTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    /// <param name="extensions">The complete &lt;ext:UBLExtensions&gt; element (signature), or null for an unsigned invoice.</param>
    /// <param name="qr">QR text; empty while computing the hash (the QR element is excluded from it anyway).</param>
    internal static string Render(ZatcaDocument doc, EInvoicingSettings seller, string? extensions, string qr)
    {
        var x = new StringBuilder();
        var cur = ZatcaConstants.Currency;
        var issued = doc.LocalIssueTime;

        x.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
        x.Append($"<Invoice xmlns=\"{UblNs}\" xmlns:cac=\"{CacNs}\" xmlns:cbc=\"{CbcNs}\" xmlns:ext=\"{ExtNs}\">\n");
        if (extensions is not null) x.Append("    ").Append(extensions).Append('\n');
        x.Append("    <cbc:ProfileID>reporting:1.0</cbc:ProfileID>\n");
        x.Append($"    <cbc:ID>{E(doc.Number)}</cbc:ID>\n");
        x.Append($"    <cbc:UUID>{doc.Uuid:D}</cbc:UUID>\n");
        x.Append($"    <cbc:IssueDate>{issued:yyyy-MM-dd}</cbc:IssueDate>\n");
        x.Append($"    <cbc:IssueTime>{issued:HH:mm:ss}</cbc:IssueTime>\n");
        // KSA-2: 01 = standard (B2B), 02 = simplified (B2C); the other five flags (third party, nominal, export, summary, self-billed) are 0.
        x.Append($"    <cbc:InvoiceTypeCode name=\"{(doc.IsSimplified ? "0200000" : "0100000")}\">{doc.TypeCode}</cbc:InvoiceTypeCode>\n");
        x.Append($"    <cbc:DocumentCurrencyCode>{cur}</cbc:DocumentCurrencyCode>\n");
        x.Append($"    <cbc:TaxCurrencyCode>{cur}</cbc:TaxCurrencyCode>\n");
        if (doc.IsNote)
        {
            x.Append("    <cac:BillingReference>\n");
            x.Append("        <cac:InvoiceDocumentReference>\n");
            x.Append($"            <cbc:ID>{E(doc.OriginalInvoiceNumber ?? "")}</cbc:ID>\n");
            x.Append("        </cac:InvoiceDocumentReference>\n");
            x.Append("    </cac:BillingReference>\n");
        }
        x.Append("    <cac:AdditionalDocumentReference>\n");
        x.Append("        <cbc:ID>ICV</cbc:ID>\n");
        x.Append($"        <cbc:UUID>{doc.Counter}</cbc:UUID>\n");
        x.Append("    </cac:AdditionalDocumentReference>\n");
        x.Append("    <cac:AdditionalDocumentReference>\n");
        x.Append("        <cbc:ID>PIH</cbc:ID>\n");
        x.Append("        <cac:Attachment>\n");
        x.Append($"            <cbc:EmbeddedDocumentBinaryObject mimeCode=\"text/plain\">{doc.PreviousHash}</cbc:EmbeddedDocumentBinaryObject>\n");
        x.Append("        </cac:Attachment>\n");
        x.Append("    </cac:AdditionalDocumentReference>\n");
        x.Append("    <cac:AdditionalDocumentReference>\n");
        x.Append("        <cbc:ID>QR</cbc:ID>\n");
        x.Append("        <cac:Attachment>\n");
        x.Append($"            <cbc:EmbeddedDocumentBinaryObject mimeCode=\"text/plain\">{qr}</cbc:EmbeddedDocumentBinaryObject>\n");
        x.Append("        </cac:Attachment>\n");
        x.Append("    </cac:AdditionalDocumentReference>\n");
        if (extensions is not null)
        {
            x.Append("    <cac:Signature>\n");
            x.Append("        <cbc:ID>urn:oasis:names:specification:ubl:signature:Invoice</cbc:ID>\n");
            x.Append("        <cbc:SignatureMethod>urn:oasis:names:specification:ubl:dsig:enveloped:xades</cbc:SignatureMethod>\n");
            x.Append("    </cac:Signature>\n");
        }

        // Seller
        x.Append("    <cac:AccountingSupplierParty>\n");
        x.Append("        <cac:Party>\n");
        x.Append("            <cac:PartyIdentification>\n");
        x.Append($"                <cbc:ID schemeID=\"CRN\">{E(seller.CrNumber)}</cbc:ID>\n");
        x.Append("            </cac:PartyIdentification>\n");
        x.Append("            <cac:PostalAddress>\n");
        x.Append($"                <cbc:StreetName>{E(seller.Street)}</cbc:StreetName>\n");
        x.Append($"                <cbc:BuildingNumber>{E(seller.BuildingNumber)}</cbc:BuildingNumber>\n");
        x.Append($"                <cbc:CitySubdivisionName>{E(seller.District)}</cbc:CitySubdivisionName>\n");
        x.Append($"                <cbc:CityName>{E(seller.City)}</cbc:CityName>\n");
        x.Append($"                <cbc:PostalZone>{E(seller.PostalCode)}</cbc:PostalZone>\n");
        x.Append("                <cac:Country>\n");
        x.Append("                    <cbc:IdentificationCode>SA</cbc:IdentificationCode>\n");
        x.Append("                </cac:Country>\n");
        x.Append("            </cac:PostalAddress>\n");
        x.Append("            <cac:PartyTaxScheme>\n");
        x.Append($"                <cbc:CompanyID>{E(seller.VatNumber)}</cbc:CompanyID>\n");
        x.Append("                <cac:TaxScheme>\n");
        x.Append("                    <cbc:ID>VAT</cbc:ID>\n");
        x.Append("                </cac:TaxScheme>\n");
        x.Append("            </cac:PartyTaxScheme>\n");
        x.Append("            <cac:PartyLegalEntity>\n");
        x.Append($"                <cbc:RegistrationName>{E(seller.SellerName)}</cbc:RegistrationName>\n");
        x.Append("            </cac:PartyLegalEntity>\n");
        x.Append("        </cac:Party>\n");
        x.Append("    </cac:AccountingSupplierParty>\n");
        // Buyer: optional for simplified (B2C) invoices.
        x.Append("    <cac:AccountingCustomerParty>\n");
        x.Append("    </cac:AccountingCustomerParty>\n");

        x.Append("    <cac:PaymentMeans>\n");
        x.Append($"        <cbc:PaymentMeansCode>{doc.PaymentMeansCode}</cbc:PaymentMeansCode>\n");
        if (doc.IsNote)
            x.Append($"        <cbc:InstructionNote>{E(string.IsNullOrWhiteSpace(doc.ReturnReason) ? (doc.IsCreditNote ? "Return of goods" : "Price adjustment") : doc.ReturnReason)}</cbc:InstructionNote>\n");
        x.Append("    </cac:PaymentMeans>\n");

        // VAT breakdown by category and rate.
        x.Append("    <cac:TaxTotal>\n");
        x.Append($"        <cbc:TaxAmount currencyID=\"{cur}\">{Amount(doc.TaxTotal)}</cbc:TaxAmount>\n");
        foreach (var (rate, taxable, tax) in doc.TaxByRate)
        {
            var (category, reasonCode, reason) = Category(rate);
            x.Append("        <cac:TaxSubtotal>\n");
            x.Append($"            <cbc:TaxableAmount currencyID=\"{cur}\">{Amount(taxable)}</cbc:TaxableAmount>\n");
            x.Append($"            <cbc:TaxAmount currencyID=\"{cur}\">{Amount(tax)}</cbc:TaxAmount>\n");
            x.Append("            <cac:TaxCategory>\n");
            x.Append($"                <cbc:ID schemeID=\"UN/ECE 5305\" schemeAgencyID=\"6\">{category}</cbc:ID>\n");
            x.Append($"                <cbc:Percent>{Amount(rate)}</cbc:Percent>\n");
            if (reasonCode is not null)
            {
                x.Append($"                <cbc:TaxExemptionReasonCode>{reasonCode}</cbc:TaxExemptionReasonCode>\n");
                x.Append($"                <cbc:TaxExemptionReason>{reason}</cbc:TaxExemptionReason>\n");
            }
            x.Append("                <cac:TaxScheme>\n");
            x.Append("                    <cbc:ID schemeID=\"UN/ECE 5153\" schemeAgencyID=\"6\">VAT</cbc:ID>\n");
            x.Append("                </cac:TaxScheme>\n");
            x.Append("            </cac:TaxCategory>\n");
            x.Append("        </cac:TaxSubtotal>\n");
        }
        x.Append("    </cac:TaxTotal>\n");
        // The VAT total again in the accounting currency (SAR), as KSA requires.
        x.Append("    <cac:TaxTotal>\n");
        x.Append($"        <cbc:TaxAmount currencyID=\"{cur}\">{Amount(doc.TaxTotal)}</cbc:TaxAmount>\n");
        x.Append("    </cac:TaxTotal>\n");

        x.Append("    <cac:LegalMonetaryTotal>\n");
        x.Append($"        <cbc:LineExtensionAmount currencyID=\"{cur}\">{Amount(doc.NetTotal)}</cbc:LineExtensionAmount>\n");
        x.Append($"        <cbc:TaxExclusiveAmount currencyID=\"{cur}\">{Amount(doc.NetTotal)}</cbc:TaxExclusiveAmount>\n");
        x.Append($"        <cbc:TaxInclusiveAmount currencyID=\"{cur}\">{Amount(doc.Total)}</cbc:TaxInclusiveAmount>\n");
        x.Append($"        <cbc:AllowanceTotalAmount currencyID=\"{cur}\">0.00</cbc:AllowanceTotalAmount>\n");
        x.Append($"        <cbc:PrepaidAmount currencyID=\"{cur}\">0.00</cbc:PrepaidAmount>\n");
        x.Append($"        <cbc:PayableAmount currencyID=\"{cur}\">{Amount(doc.Total)}</cbc:PayableAmount>\n");
        x.Append("    </cac:LegalMonetaryTotal>\n");

        for (var i = 0; i < doc.Lines.Count; i++)
        {
            var line = doc.Lines[i];
            var (category, _, _) = Category(line.TaxRate);
            // Discounts are already inside the net amount, so the net unit price carries them (extra decimals keep qty × price = net).
            var unitPrice = line.Quantity == 0 ? 0 : Math.Round(line.NetAmount / line.Quantity, 6, MidpointRounding.AwayFromZero);
            x.Append("    <cac:InvoiceLine>\n");
            x.Append($"        <cbc:ID>{i + 1}</cbc:ID>\n");
            x.Append($"        <cbc:InvoicedQuantity unitCode=\"{UnitCode(line.Unit)}\">{line.Quantity.ToString("0.######", CultureInfo.InvariantCulture)}</cbc:InvoicedQuantity>\n");
            x.Append($"        <cbc:LineExtensionAmount currencyID=\"{cur}\">{Amount(line.NetAmount)}</cbc:LineExtensionAmount>\n");
            x.Append("        <cac:TaxTotal>\n");
            x.Append($"            <cbc:TaxAmount currencyID=\"{cur}\">{Amount(line.TaxAmount)}</cbc:TaxAmount>\n");
            x.Append($"            <cbc:RoundingAmount currencyID=\"{cur}\">{Amount(line.NetAmount + line.TaxAmount)}</cbc:RoundingAmount>\n");
            x.Append("        </cac:TaxTotal>\n");
            x.Append("        <cac:Item>\n");
            x.Append($"            <cbc:Name>{E(line.Name)}</cbc:Name>\n");
            x.Append("            <cac:ClassifiedTaxCategory>\n");
            x.Append($"                <cbc:ID>{category}</cbc:ID>\n");
            x.Append($"                <cbc:Percent>{Amount(line.TaxRate)}</cbc:Percent>\n");
            x.Append("                <cac:TaxScheme>\n");
            x.Append("                    <cbc:ID>VAT</cbc:ID>\n");
            x.Append("                </cac:TaxScheme>\n");
            x.Append("            </cac:ClassifiedTaxCategory>\n");
            x.Append("        </cac:Item>\n");
            x.Append("        <cac:Price>\n");
            x.Append($"            <cbc:PriceAmount currencyID=\"{cur}\">{unitPrice.ToString("0.00####", CultureInfo.InvariantCulture)}</cbc:PriceAmount>\n");
            x.Append("        </cac:Price>\n");
            x.Append("    </cac:InvoiceLine>\n");
        }

        x.Append("</Invoice>\n");
        return x.ToString();
    }

    /// <summary>
    /// VAT category: S = standard rate. 0% is written as O (outside the scope of VAT) with reason VATEX-SA-OOS.
    /// Zero-rated (Z) or exempt (E) goods need their own VATEX code per product; that is not modelled yet.
    /// </summary>
    private static (string Category, string? ReasonCode, string? Reason) Category(decimal rate) =>
        rate > 0 ? ("S", null, null) : ("O", "VATEX-SA-OOS", "Not subject to VAT");

    private static string UnitCode(string unit) => unit.Trim().ToLowerInvariant() switch
    {
        "kg" => "KGM",
        "g" => "GRM",
        "l" or "liter" or "litre" => "LTR",
        "m" => "MTR",
        _ => "PCE",
    };

    private static string E(string value) => SecurityElement.Escape(value) ?? "";
}
