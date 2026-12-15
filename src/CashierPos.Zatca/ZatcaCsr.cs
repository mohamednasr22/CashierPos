using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CashierPos.Zatca;

/// <summary>Which ZATCA Fatoora platform a terminal talks to. Each has its own certificates.</summary>
public enum ZatcaEnvironment
{
    /// <summary>Developer portal: open sandbox for integration testing, fixed OTP, test certificates.</summary>
    Sandbox = 0,
    /// <summary>Simulation: the taxpayer's real data on a test platform (OTP from the simulation portal).</summary>
    Simulation = 1,
    /// <summary>Core: real invoices.</summary>
    Production = 2,
}

/// <summary>What goes into the terminal's certificate signing request (ZATCA "EGS unit" details).</summary>
/// <param name="CommonName">Unique name of this unit, e.g. "CashierPos-D01".</param>
/// <param name="SerialNumber">"1-solution|2-model or version|3-unit serial", as ZATCA requires.</param>
/// <param name="VatNumber">The taxpayer's 15-digit VAT number.</param>
/// <param name="OrganizationUnit">Branch name (or, in a VAT group, the member's 10-digit TIN).</param>
/// <param name="OrganizationName">Taxpayer name.</param>
/// <param name="InvoiceType">Four flags: standard, simplified, then two reserved. "0100" = simplified (B2C) only.</param>
/// <param name="Location">Branch address.</param>
/// <param name="Industry">Business category, e.g. "Retail".</param>
public sealed record ZatcaCsrRequest(
    string CommonName,
    string SerialNumber,
    string VatNumber,
    string OrganizationUnit,
    string OrganizationName,
    string InvoiceType,
    string Location,
    string Industry);

/// <summary>Creates the terminal key (secp256k1) and the certificate signing request ZATCA issues the CSID for.</summary>
public static class ZatcaCsr
{
    private const string TemplateNameOid = "1.3.6.1.4.1.311.20.2";

    public static ECDsa CreateKey() => ECDsa.Create(ECCurve.CreateFromFriendlyName("secp256k1"));

    /// <summary>Certificate template name ZATCA expects in the CSR for each platform.</summary>
    public static string TemplateName(ZatcaEnvironment environment) => environment switch
    {
        ZatcaEnvironment.Sandbox => "TSTZATCA-Code-Signing",
        ZatcaEnvironment.Simulation => "PREZATCA-Code-Signing",
        _ => "ZATCA-Code-Signing",
    };

    /// <summary>PKCS#10 request in PEM, signed with <paramref name="key"/> (ECDSA SHA-256).</summary>
    public static string Create(ZatcaCsrRequest r, ECDsa key, ZatcaEnvironment environment)
    {
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCountryOrRegion("SA");
        subject.AddOrganizationalUnitName(r.OrganizationUnit);
        subject.AddOrganizationName(r.OrganizationName);
        subject.AddCommonName(r.CommonName);

        var request = new CertificateRequest(subject.Build(), key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509Extension(TemplateNameOid, TemplateNameValue(TemplateName(environment)), critical: false));
        request.CertificateExtensions.Add(new X509Extension("2.5.29.17", SubjectAltName(r), critical: false));
        return request.CreateSigningRequestPem();
    }

    private static byte[] TemplateNameValue(string name)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        writer.WriteCharacterString(UniversalTagNumber.PrintableString, name);
        return writer.Encode();
    }

    /// <summary>subjectAltName with one directoryName holding the EGS details (serial, VAT, invoice types, address, industry).</summary>
    private static byte[] SubjectAltName(ZatcaCsrRequest r)
    {
        var name = new X500DistinguishedNameBuilder();
        name.Add("2.5.4.4", r.SerialNumber, UniversalTagNumber.UTF8String);                       // SN: EGS serial number
        name.Add("0.9.2342.19200300.100.1.1", r.VatNumber, UniversalTagNumber.UTF8String);        // UID: VAT number
        name.Add("2.5.4.12", r.InvoiceType, UniversalTagNumber.UTF8String);                       // title: invoice types
        name.Add("2.5.4.26", r.Location, UniversalTagNumber.UTF8String);                          // registeredAddress
        name.Add("2.5.4.15", r.Industry, UniversalTagNumber.UTF8String);                          // businessCategory

        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true)))
            writer.WriteEncodedValue(name.Build().RawData);
        return writer.Encode();
    }
}
