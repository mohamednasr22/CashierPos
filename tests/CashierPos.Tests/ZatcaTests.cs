using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using CashierPos.Domain.EInvoicing;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Sales;
using CashierPos.Zatca;

namespace CashierPos.Tests;

public class ZatcaTests
{
    private static readonly EInvoicingSettings Seller = new()
    {
        Country = "SA",
        SellerName = "شركة التجربة المحدودة",
        VatNumber = "399999999900003",
        CrNumber = "1010010000",
        Street = "الأمير سلطان",
        BuildingNumber = "2322",
        District = "المربع",
        City = "الرياض",
        PostalCode = "23333",
    };

    private static ZatcaDocument Doc(long counter = 1, string? pih = null, EInvoiceKind kind = EInvoiceKind.SimplifiedInvoice) => new(
        Number: $"D01-{counter:D6}",
        Uuid: Guid.Parse("3cf5ee18-ee25-44ea-a444-2c37ba7f28be"),
        Counter: counter,
        PreviousHash: pih ?? ZatcaConstants.InitialPreviousHash,
        IssuedAt: new DateTimeOffset(2026, 12, 10, 9, 30, 15, TimeSpan.Zero),
        Kind: kind,
        Lines:
        [
            new ZatcaLine("مياه 330 مل", 2, "pcs", 4.35m, 15m, 0.65m),
            new ZatcaLine("موز & تفاح <1kg>", 0.735m, "kg", 6.39m, 15m, 0.96m),
        ],
        PaymentMeansCode: "10",
        OriginalInvoiceNumber: kind == EInvoiceKind.SimplifiedCreditNote ? "D01-000001" : null);

    private static ZatcaSigningKey TestKey()
    {
        var key = ECDsa.Create(ECCurve.CreateFromFriendlyName("secp256k1"));
        var request = new CertificateRequest("CN=D01, O=Test, C=SA", key, HashAlgorithmName.SHA256);
        var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return new ZatcaSigningKey(key, X509CertificateLoader.LoadCertificate(cert.RawData));
    }

    private static XmlDocument Parse(string xml, out XmlNamespaceManager ns)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(xml);
        ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("inv", ZatcaXml.UblNs);
        ns.AddNamespace("cac", ZatcaXml.CacNs);
        ns.AddNamespace("cbc", ZatcaXml.CbcNs);
        ns.AddNamespace("ext", ZatcaXml.ExtNs);
        ns.AddNamespace("ds", ZatcaSignature.DsNs);
        ns.AddNamespace("xades", ZatcaSignature.XadesNs);
        return doc;
    }

    [Fact]
    public void Initial_previous_hash_is_base64_of_hex_sha256_of_zero()
    {
        var hex = Convert.ToHexStringLower(SHA256.HashData("0"u8));
        Assert.Equal(ZatcaConstants.InitialPreviousHash, Convert.ToBase64String(Encoding.UTF8.GetBytes(hex)));
    }

    [Fact]
    public void Qr_phase1_round_trips_the_five_fields()
    {
        var qr = ZatcaQr.Phase1(Seller.SellerName, Seller.VatNumber, "2026-12-10T12:30:15", 11.5m, 1.5m);
        var fields = ZatcaQr.Decode(qr);
        Assert.Equal([1, 2, 3, 4, 5], fields.Select(f => (int)f.Tag));
        Assert.Equal(Seller.SellerName, Encoding.UTF8.GetString(fields[0].Value));
        Assert.Equal("11.50", Encoding.UTF8.GetString(fields[3].Value));
        Assert.Equal("1.50", Encoding.UTF8.GetString(fields[4].Value));
    }

    [Fact]
    public void Unsigned_invoice_has_phase1_qr_and_a_stable_hash()
    {
        var result = ZatcaInvoiceGenerator.Generate(Doc(), Seller, key: null);

        Assert.False(result.Signed);
        Assert.Equal(5, ZatcaQr.Decode(result.Qr).Count);
        Assert.Equal(result.Hash, ZatcaCrypto.InvoiceHash(result.Xml));
        Assert.Equal(result.Hash, ZatcaInvoiceGenerator.Generate(Doc(), Seller, key: null).Hash);
        Assert.DoesNotContain("UBLExtensions", result.Xml);
    }

    [Fact]
    public void Xml_carries_the_required_ksa_fields_and_totals()
    {
        var xml = ZatcaInvoiceGenerator.Generate(Doc(counter: 7), Seller, key: null).Xml;
        var doc = Parse(xml, out var ns);
        string Text(string path) => doc.SelectSingleNode(path, ns)?.InnerText ?? throw new Xunit.Sdk.XunitException("missing " + path);

        Assert.Equal("reporting:1.0", Text("/inv:Invoice/cbc:ProfileID"));
        Assert.Equal("388", Text("/inv:Invoice/cbc:InvoiceTypeCode"));
        Assert.Equal("0200000", doc.SelectSingleNode("/inv:Invoice/cbc:InvoiceTypeCode/@name", ns)!.Value);
        Assert.Equal("2026-12-10", Text("/inv:Invoice/cbc:IssueDate"));
        Assert.Equal("12:30:15", Text("/inv:Invoice/cbc:IssueTime")); // 09:30 UTC = 12:30 in Riyadh
        Assert.Equal("7", Text("//cac:AdditionalDocumentReference[cbc:ID='ICV']/cbc:UUID"));
        Assert.Equal(ZatcaConstants.InitialPreviousHash, Text("//cac:AdditionalDocumentReference[cbc:ID='PIH']//cbc:EmbeddedDocumentBinaryObject"));
        Assert.Equal("399999999900003", Text("//cac:AccountingSupplierParty//cbc:CompanyID"));

        Assert.Equal("10.74", Text("//cac:LegalMonetaryTotal/cbc:TaxExclusiveAmount"));
        Assert.Equal("12.35", Text("//cac:LegalMonetaryTotal/cbc:TaxInclusiveAmount"));
        Assert.Equal("12.35", Text("//cac:LegalMonetaryTotal/cbc:PayableAmount"));
        Assert.Equal("1.61", Text("/inv:Invoice/cac:TaxTotal[1]/cbc:TaxAmount"));
        Assert.Equal("KGM", doc.SelectSingleNode("//cac:InvoiceLine[2]/cbc:InvoicedQuantity/@unitCode", ns)!.Value);
        // Special characters in names are escaped, not breaking the XML.
        Assert.Equal("موز & تفاح <1kg>", Text("//cac:InvoiceLine[2]//cbc:Name"));
    }

    [Fact]
    public void Credit_note_references_the_original_invoice()
    {
        var xml = ZatcaInvoiceGenerator.Generate(Doc(kind: EInvoiceKind.SimplifiedCreditNote), Seller, key: null).Xml;
        var doc = Parse(xml, out var ns);
        Assert.Equal("381", doc.SelectSingleNode("/inv:Invoice/cbc:InvoiceTypeCode", ns)!.InnerText);
        Assert.Equal("D01-000001", doc.SelectSingleNode("//cac:BillingReference//cbc:ID", ns)!.InnerText);
        Assert.NotNull(doc.SelectSingleNode("//cac:PaymentMeans/cbc:InstructionNote", ns));
    }

    [Fact]
    public void Signed_invoice_verifies_with_the_terminal_certificate()
    {
        using var key = TestKey();
        var result = ZatcaInvoiceGenerator.Generate(Doc(), Seller, key);
        var doc = Parse(result.Xml, out var ns);

        Assert.True(result.Signed);
        // Invoice digest in the signature = hash recomputed from the final XML.
        Assert.Equal(result.Hash, ZatcaCrypto.InvoiceHash(result.Xml));
        Assert.Equal(result.Hash, doc.SelectSingleNode("//ds:Reference[@Id='invoiceSignedData']/ds:DigestValue", ns)!.InnerText);
        // Signature value verifies against the hash with the certificate's public key.
        var signature = doc.SelectSingleNode("//ds:SignatureValue", ns)!.InnerText;
        Assert.True(ZatcaCrypto.Verify(result.Hash, signature, key.Certificate));
        // Signed-properties digest matches the block in the document.
        Assert.Equal(ZatcaCrypto.SignedPropertiesDigest(result.Xml),
            doc.SelectSingleNode("//ds:Reference[@URI='#xadesSignedProperties']/ds:DigestValue", ns)!.InnerText);
        Assert.Equal(ZatcaCrypto.CertificateDigest(key.Certificate), doc.SelectSingleNode("//xades:CertDigest/ds:DigestValue", ns)!.InnerText);
        // QR is Phase 2 (9 fields) and carries the same hash, signature and public key.
        var qr = ZatcaQr.Decode(result.Qr);
        Assert.Equal(9, qr.Count);
        Assert.Equal(result.Hash, Encoding.UTF8.GetString(qr[5].Value));
        Assert.Equal(signature, Encoding.UTF8.GetString(qr[6].Value));
        Assert.Equal(ZatcaCrypto.PublicKey(key.Certificate), qr[7].Value);
        Assert.Equal(result.Qr, doc.SelectSingleNode("//cac:AdditionalDocumentReference[cbc:ID='QR']//cbc:EmbeddedDocumentBinaryObject", ns)!.InnerText);
    }

    [Fact]
    public void Tampering_with_an_amount_breaks_the_hash()
    {
        using var key = TestKey();
        var result = ZatcaInvoiceGenerator.Generate(Doc(), Seller, key);
        var tampered = result.Xml.Replace("<cbc:PayableAmount currencyID=\"SAR\">12.35<", "<cbc:PayableAmount currencyID=\"SAR\">2.35<");
        Assert.NotEqual(result.Xml, tampered);
        Assert.NotEqual(result.Hash, ZatcaCrypto.InvoiceHash(tampered));
    }

    [Fact]
    public void Signed_properties_digest_uses_the_zatca_serialisation()
    {
        using var key = TestKey();
        var xml = ZatcaInvoiceGenerator.Generate(Doc(), Seller, key).Xml;
        var start = xml.IndexOf("<xades:SignedProperties", StringComparison.Ordinal);
        var end = xml.IndexOf("</xades:SignedProperties>", StringComparison.Ordinal) + "</xades:SignedProperties>".Length;
        // What ZATCA's validator hashes: the element as written, plus the namespace declarations it inherits.
        var expected = xml[start..end]
            .Replace("<xades:SignedProperties ", $"<xades:SignedProperties xmlns:xades=\"{ZatcaSignature.XadesNs}\" ");
        expected = System.Text.RegularExpressions.Regex.Replace(expected, "<ds:(\\w+)", m => $"<ds:{m.Groups[1].Value} xmlns:ds=\"{ZatcaSignature.DsNs}\"");
        Assert.Equal(ZatcaCrypto.HexThenBase64(expected), ZatcaCrypto.SignedPropertiesDigest(xml));
    }

    [Fact]
    public void Each_invoice_chains_to_the_previous_hash()
    {
        var first = ZatcaInvoiceGenerator.Generate(Doc(counter: 1), Seller, key: null);
        var second = ZatcaInvoiceGenerator.Generate(Doc(counter: 2, pih: first.Hash), Seller, key: null);
        Assert.Contains($">{first.Hash}</cbc:EmbeddedDocumentBinaryObject>", second.Xml);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Fact]
    public void Mapping_uses_line_totals_so_the_xml_matches_the_receipt()
    {
        var invoice = new Invoice
        {
            Number = "D01-000009",
            IssuedAt = DateTimeOffset.UtcNow,
            Total = 23m,
            TaxTotal = 3m,
            Lines =
            [
                new InvoiceLine { ProductName = "A", Quantity = 1, UnitPrice = 11.5m, TaxRate = 15, TaxAmount = 1.5m, LineTotal = 11.5m },
                new InvoiceLine { ProductName = "B", Quantity = 1, UnitPrice = 11.5m, TaxRate = 15, TaxAmount = 1.5m, LineTotal = 11.5m },
            ],
            Payments = [new Payment { Method = PaymentMethod.Card, Amount = 23m }],
        };
        var doc = ZatcaMapping.ToDocument(invoice, Guid.NewGuid(), 9, ZatcaConstants.InitialPreviousHash);
        Assert.Equal(invoice.Total, doc.Total);
        Assert.Equal(invoice.TaxTotal, doc.TaxTotal);
        Assert.Equal("48", doc.PaymentMeansCode);
    }

    [Fact]
    public void Till_totals_in_zatca_mode_match_the_e_invoice_and_its_vat_rules()
    {
        // Price the cart the way the till does in Saudi mode, then map it to the e-invoice.
        var priced = new List<CashierPos.Application.Pricing.PricedLine>
        {
            new(0, 1, 45m, 15m), new(1, 0.735m, 55m, 15m), new(2, 3, 2.35m, 15m), new(3, 1, 9.99m, 0m),
        };
        var totals = CashierPos.Application.Pricing.InvoiceCalculator.Calculate(
            priced, CashierPos.Application.Pricing.DiscountResult.None, manualDiscountPercent: 7, pricesIncludeTax: true, vatFromNet: true);
        var invoice = new Invoice { Number = "D01-000010", IssuedAt = DateTimeOffset.UtcNow, TaxTotal = totals.TaxTotal, Total = totals.Total };
        for (var i = 0; i < priced.Count; i++)
            invoice.Lines.Add(new InvoiceLine
            {
                ProductName = $"P{i}", Quantity = priced[i].Quantity, UnitPrice = priced[i].UnitPrice, TaxRate = priced[i].TaxRate,
                TaxAmount = totals.Lines[i].TaxAmount, LineTotal = totals.Lines[i].NetTotal, Discount = totals.Lines[i].Discount,
            });

        var doc = ZatcaMapping.ToDocument(invoice, Guid.NewGuid(), 10, ZatcaConstants.InitialPreviousHash);

        Assert.Equal(invoice.Total, doc.Total);
        Assert.Equal(invoice.TaxTotal, doc.TaxTotal);
        foreach (var line in doc.Lines)
            Assert.Equal(Math.Round(line.NetAmount * line.TaxRate / 100m, 2, MidpointRounding.AwayFromZero), line.TaxAmount); // BR-KSA-50
        foreach (var (rate, taxable, tax) in doc.TaxByRate)
            Assert.Equal(Math.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero), tax); // BR-S-09

        var xml = Parse(ZatcaInvoiceGenerator.Generate(doc, Seller, key: null).Xml, out var ns);
        decimal Amount(string path) => decimal.Parse(xml.SelectSingleNode(path, ns)!.InnerText, System.Globalization.CultureInfo.InvariantCulture);
        // BR-CO-15: inclusive = exclusive + VAT
        Assert.Equal(Amount("//cac:LegalMonetaryTotal/cbc:TaxExclusiveAmount") + Amount("/inv:Invoice/cac:TaxTotal[1]/cbc:TaxAmount"),
            Amount("//cac:LegalMonetaryTotal/cbc:TaxInclusiveAmount"));
        Assert.Equal(invoice.Total, Amount("//cac:LegalMonetaryTotal/cbc:PayableAmount"));
    }

    [Fact]
    public void Seller_validation_catches_bad_vat_and_address()
    {
        Assert.Empty(ZatcaMapping.Validate(Seller));
        var bad = new EInvoicingSettings { Country = "SA", SellerName = "x", VatNumber = "123", CrNumber = "1", Street = "s", BuildingNumber = "12", District = "d", City = "c", PostalCode = "1" };
        var errors = ZatcaMapping.Validate(bad);
        Assert.Equal(3, errors.Count);
    }
}
