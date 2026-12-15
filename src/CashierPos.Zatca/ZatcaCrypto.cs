using System.Formats.Asn1;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace CashierPos.Zatca;

/// <summary>
/// ZATCA's security features: invoice hash, ECDSA signature, certificate digest and the XAdES signed-properties digest.
/// The formulas follow ZATCA's "E-Invoice Security Features Implementation Standard" and the behaviour of its SDK validator
/// (including the hex-then-base64 digests for the certificate and the signed properties).
/// </summary>
public static class ZatcaCrypto
{
    /// <summary>
    /// SHA-256 of the canonical invoice without the UBL extensions (signature), the cac:Signature block and the QR reference.
    /// Returned as base64 of the raw digest. This value is the invoice's DigestValue and the next invoice's PIH.
    /// </summary>
    public static string InvoiceHash(string xml)
    {
        var doc = Load(xml);
        var ns = Namespaces(doc);
        foreach (var path in new[] { "//ext:UBLExtensions", "/inv:Invoice/cac:Signature", "//cac:AdditionalDocumentReference[cbc:ID='QR']" })
            foreach (var node in doc.SelectNodes(path, ns)!.Cast<XmlNode>().ToList())
                node.ParentNode!.RemoveChild(node);

        // C14N 1.0 and 1.1 give the same bytes for UBL invoices (no xml:id / xml:base attributes).
        var c14n = new XmlDsigC14NTransform(includeComments: false);
        c14n.LoadInput(doc);
        using var stream = (Stream)c14n.GetOutput(typeof(Stream));
        return Convert.ToBase64String(SHA256.HashData(stream));
    }

    /// <summary>ECDSA (SHA-256) over the raw invoice hash bytes, DER-encoded, base64.</summary>
    public static string Sign(string invoiceHash, ECDsa key) =>
        Convert.ToBase64String(key.SignData(Convert.FromBase64String(invoiceHash), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

    public static bool Verify(string invoiceHash, string signature, X509Certificate2 certificate)
    {
        using var key = certificate.GetECDsaPublicKey() ?? throw new InvalidOperationException("The certificate has no EC public key.");
        return key.VerifyData(Convert.FromBase64String(invoiceHash), Convert.FromBase64String(signature), HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);
    }

    /// <summary>The certificate as ZATCA prints it in ds:X509Certificate: base64 DER on one line.</summary>
    public static string CertificateBase64(X509Certificate2 certificate) => Convert.ToBase64String(certificate.RawData);

    /// <summary>xades:CertDigest — base64 of the hex SHA-256 of the base64 certificate text.</summary>
    public static string CertificateDigest(X509Certificate2 certificate) => HexThenBase64(CertificateBase64(certificate));

    /// <summary>Issuer as "CN=…, DC=…" and the serial number in decimal, for xades:IssuerSerial.</summary>
    public static (string Issuer, string Serial) IssuerSerial(X509Certificate2 certificate) =>
        (certificate.IssuerName.Name,
         new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true).ToString(CultureInfo.InvariantCulture));

    /// <summary>QR tag 8: the public key as DER SubjectPublicKeyInfo.</summary>
    public static byte[] PublicKey(X509Certificate2 certificate) => certificate.PublicKey.ExportSubjectPublicKeyInfo();

    /// <summary>QR tag 9: the CA's signature on the certificate (the BIT STRING at the end of the certificate).</summary>
    public static byte[] CertificateSignature(X509Certificate2 certificate)
    {
        var reader = new AsnReader(certificate.RawData, AsnEncodingRules.DER);
        var cert = reader.ReadSequence();
        cert.ReadEncodedValue(); // tbsCertificate
        cert.ReadEncodedValue(); // signatureAlgorithm
        return cert.ReadBitString(out _);
    }

    /// <summary>
    /// Digest of xades:SignedProperties as it appears in the signed document: the element is serialised with the namespace
    /// declarations it needs, empty elements self-closed and whitespace kept; then base64 of the hex SHA-256.
    /// </summary>
    public static string SignedPropertiesDigest(string signedXml)
    {
        var doc = Load(signedXml);
        var ns = Namespaces(doc);
        var element = doc.SelectSingleNode("//xades:SignedProperties", ns) as XmlElement
                      ?? throw new InvalidOperationException("xades:SignedProperties not found.");
        var text = new StringBuilder();
        Serialize(element, text, new Dictionary<string, string>());
        return HexThenBase64(text.ToString());
    }

    internal static string HexThenBase64(string value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)))));

    internal static XmlDocument Load(string xml)
    {
        var doc = new XmlDocument { PreserveWhitespace = true };
        doc.LoadXml(xml);
        return doc;
    }

    internal static XmlNamespaceManager Namespaces(XmlDocument doc)
    {
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("inv", ZatcaXml.UblNs);
        ns.AddNamespace("cac", ZatcaXml.CacNs);
        ns.AddNamespace("cbc", ZatcaXml.CbcNs);
        ns.AddNamespace("ext", ZatcaXml.ExtNs);
        ns.AddNamespace("ds", ZatcaSignature.DsNs);
        ns.AddNamespace("xades", ZatcaSignature.XadesNs);
        return ns;
    }

    /// <param name="declared">Prefix → namespace already declared by an ancestor inside the serialised subtree.</param>
    private static void Serialize(XmlNode node, StringBuilder text, Dictionary<string, string> declared)
    {
        switch (node)
        {
            case XmlElement element:
            {
                var scope = new Dictionary<string, string>(declared);
                text.Append('<').Append(element.Name);
                if (!scope.TryGetValue(element.Prefix, out var uri) || uri != element.NamespaceURI)
                {
                    text.Append(element.Prefix.Length == 0 ? " xmlns" : " xmlns:" + element.Prefix)
                        .Append("=\"").Append(element.NamespaceURI).Append('"');
                    scope[element.Prefix] = element.NamespaceURI;
                }
                foreach (XmlAttribute attribute in element.Attributes)
                {
                    if (attribute.Prefix == "xmlns" || attribute.Name == "xmlns") continue;
                    text.Append(' ').Append(attribute.Name).Append("=\"").Append(EscapeAttribute(attribute.Value)).Append('"');
                }
                if (!element.HasChildNodes)
                {
                    text.Append("/>");
                    break;
                }
                text.Append('>');
                foreach (XmlNode child in element.ChildNodes) Serialize(child, text, scope);
                text.Append("</").Append(element.Name).Append('>');
                break;
            }
            case XmlText or XmlWhitespace or XmlSignificantWhitespace:
                text.Append(EscapeText(node.Value ?? ""));
                break;
        }
    }

    private static string EscapeText(string value) => value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string EscapeAttribute(string value) => EscapeText(value).Replace("\"", "&quot;");
}
