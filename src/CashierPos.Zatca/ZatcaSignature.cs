using System.Globalization;
using System.Security;
using System.Text;
using CashierPos.Domain.EInvoicing;

namespace CashierPos.Zatca;

/// <summary>Builds the enveloped XAdES signature block (ext:UBLExtensions) that ZATCA requires on Phase 2 invoices.</summary>
public static class ZatcaSignature
{
    public const string DsNs = "http://www.w3.org/2000/09/xmldsig#";
    public const string XadesNs = "http://uri.etsi.org/01903/v1.3.2#";

    internal const string SignedPropertiesDigestPlaceholder = "__SIGNED_PROPERTIES_DIGEST__";

    /// <summary>
    /// The signature block. Indented to sit at the invoice's first child level (4 spaces). The signed-properties digest is
    /// left as a placeholder: it can only be computed once the block is inside the document.
    /// </summary>
    internal static string Block(string invoiceHash, string signature, string certificateBase64, string certificateDigest,
        string issuer, string serial, DateTime signingTime)
    {
        var time = signingTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var lines = new[]
        {
            "<ext:UBLExtensions>",
            "    <ext:UBLExtension>",
            "        <ext:ExtensionURI>urn:oasis:names:specification:ubl:dsig:enveloped:xades</ext:ExtensionURI>",
            "        <ext:ExtensionContent>",
            "            <sig:UBLDocumentSignatures xmlns:sig=\"urn:oasis:names:specification:ubl:schema:xsd:CommonSignatureComponents-2\" xmlns:sac=\"urn:oasis:names:specification:ubl:schema:xsd:SignatureAggregateComponents-2\" xmlns:sbc=\"urn:oasis:names:specification:ubl:schema:xsd:SignatureBasicComponents-2\">",
            "                <sac:SignatureInformation>",
            "                    <cbc:ID>urn:oasis:names:specification:ubl:signature:1</cbc:ID>",
            "                    <sbc:ReferencedSignatureID>urn:oasis:names:specification:ubl:signature:Invoice</sbc:ReferencedSignatureID>",
            $"                    <ds:Signature xmlns:ds=\"{DsNs}\" Id=\"signature\">",
            "                        <ds:SignedInfo>",
            "                            <ds:CanonicalizationMethod Algorithm=\"http://www.w3.org/2006/12/xml-c14n11\"/>",
            "                            <ds:SignatureMethod Algorithm=\"http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256\"/>",
            "                            <ds:Reference Id=\"invoiceSignedData\" URI=\"\">",
            "                                <ds:Transforms>",
            "                                    <ds:Transform Algorithm=\"http://www.w3.org/TR/1999/REC-xpath-19991116\">",
            "                                        <ds:XPath>not(//ancestor-or-self::ext:UBLExtensions)</ds:XPath>",
            "                                    </ds:Transform>",
            "                                    <ds:Transform Algorithm=\"http://www.w3.org/TR/1999/REC-xpath-19991116\">",
            "                                        <ds:XPath>not(//ancestor-or-self::cac:Signature)</ds:XPath>",
            "                                    </ds:Transform>",
            "                                    <ds:Transform Algorithm=\"http://www.w3.org/TR/1999/REC-xpath-19991116\">",
            "                                        <ds:XPath>not(//ancestor-or-self::cac:AdditionalDocumentReference[cbc:ID='QR'])</ds:XPath>",
            "                                    </ds:Transform>",
            "                                    <ds:Transform Algorithm=\"http://www.w3.org/2006/12/xml-c14n11\"/>",
            "                                </ds:Transforms>",
            "                                <ds:DigestMethod Algorithm=\"http://www.w3.org/2001/04/xmlenc#sha256\"/>",
            $"                                <ds:DigestValue>{invoiceHash}</ds:DigestValue>",
            "                            </ds:Reference>",
            "                            <ds:Reference Type=\"http://www.w3.org/2000/09/xmldsig#SignatureProperties\" URI=\"#xadesSignedProperties\">",
            "                                <ds:DigestMethod Algorithm=\"http://www.w3.org/2001/04/xmlenc#sha256\"/>",
            $"                                <ds:DigestValue>{SignedPropertiesDigestPlaceholder}</ds:DigestValue>",
            "                            </ds:Reference>",
            "                        </ds:SignedInfo>",
            $"                        <ds:SignatureValue>{signature}</ds:SignatureValue>",
            "                        <ds:KeyInfo>",
            "                            <ds:X509Data>",
            $"                                <ds:X509Certificate>{certificateBase64}</ds:X509Certificate>",
            "                            </ds:X509Data>",
            "                        </ds:KeyInfo>",
            "                        <ds:Object>",
            $"                            <xades:QualifyingProperties xmlns:xades=\"{XadesNs}\" Target=\"signature\">",
            "                                <xades:SignedProperties Id=\"xadesSignedProperties\">",
            "                                    <xades:SignedSignatureProperties>",
            $"                                        <xades:SigningTime>{time}</xades:SigningTime>",
            "                                        <xades:SigningCertificate>",
            "                                            <xades:Cert>",
            "                                                <xades:CertDigest>",
            "                                                    <ds:DigestMethod Algorithm=\"http://www.w3.org/2001/04/xmlenc#sha256\"/>",
            $"                                                    <ds:DigestValue>{certificateDigest}</ds:DigestValue>",
            "                                                </xades:CertDigest>",
            "                                                <xades:IssuerSerial>",
            $"                                                    <ds:X509IssuerName>{SecurityElement.Escape(issuer)}</ds:X509IssuerName>",
            $"                                                    <ds:X509SerialNumber>{serial}</ds:X509SerialNumber>",
            "                                                </xades:IssuerSerial>",
            "                                            </xades:Cert>",
            "                                        </xades:SigningCertificate>",
            "                                    </xades:SignedSignatureProperties>",
            "                                </xades:SignedProperties>",
            "                            </xades:QualifyingProperties>",
            "                        </ds:Object>",
            "                    </ds:Signature>",
            "                </sac:SignatureInformation>",
            "            </sig:UBLDocumentSignatures>",
            "        </ext:ExtensionContent>",
            "    </ext:UBLExtension>",
            "</ext:UBLExtensions>",
        };

        var block = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) block.Append("\n    ");
            block.Append(lines[i]);
        }
        return block.ToString();
    }
}

/// <summary>Issues one ZATCA e-invoice: XML, hash, signature (when the terminal has its certificate) and QR.</summary>
public static class ZatcaInvoiceGenerator
{
    public static ZatcaResult Generate(ZatcaDocument doc, EInvoicingSettings seller, ZatcaSigningKey? key, DateTimeOffset? signingTime = null)
    {
        var timestamp = ZatcaXml.Timestamp(doc);

        if (key is null)
        {
            // Phase 1: not signed; the QR carries the five basic fields. Still hashed and chained.
            var qr1 = ZatcaQr.Phase1(seller.SellerName, seller.VatNumber, timestamp, doc.Total, doc.TaxTotal);
            var xml1 = ZatcaXml.Render(doc, seller, extensions: null, qr1);
            return new ZatcaResult(xml1, ZatcaCrypto.InvoiceHash(xml1), qr1, Signed: false);
        }

        // 1. Hash the invoice. The signature block and the QR are excluded from the hash, so a stub is enough here.
        var hash = ZatcaCrypto.InvoiceHash(ZatcaXml.Render(doc, seller, "<ext:UBLExtensions></ext:UBLExtensions>", ""));

        // 2. Sign the hash and describe the certificate.
        var signature = ZatcaCrypto.Sign(hash, key.PrivateKey);
        var cert = key.Certificate;
        // ZATCA's developer portal does not check this, so check it here: a key that does not match the certificate would
        // produce invoices that the real platform rejects.
        if (!ZatcaCrypto.Verify(hash, signature, cert))
            throw new InvalidOperationException("The ZATCA private key does not match the installed certificate.");
        var (issuer, serial) = ZatcaCrypto.IssuerSerial(cert);
        var when = (signingTime ?? DateTimeOffset.UtcNow).ToOffset(ZatcaConstants.SaudiOffset).DateTime;
        var block = ZatcaSignature.Block(hash, signature, ZatcaCrypto.CertificateBase64(cert), ZatcaCrypto.CertificateDigest(cert),
            issuer, serial, when);

        // 3. QR with the Phase 2 fields.
        var qr = ZatcaQr.Phase2(seller.SellerName, seller.VatNumber, timestamp, doc.Total, doc.TaxTotal,
            hash, signature, ZatcaCrypto.PublicKey(cert), ZatcaCrypto.CertificateSignature(cert));

        // 4. Put it together, then fill in the signed-properties digest from the block as it sits in the document.
        var xml = ZatcaXml.Render(doc, seller, block, qr);
        var digest = ZatcaCrypto.SignedPropertiesDigest(xml);
        xml = xml.Replace(ZatcaSignature.SignedPropertiesDigestPlaceholder, digest);

        // The hash must not depend on the signature or the QR; check it before the invoice is issued.
        if (ZatcaCrypto.InvoiceHash(xml) != hash)
            throw new InvalidOperationException("ZATCA invoice hash changed after signing.");

        return new ZatcaResult(xml, hash, qr, Signed: true);
    }
}
