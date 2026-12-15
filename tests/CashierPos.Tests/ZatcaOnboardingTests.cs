using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using CashierPos.Domain.EInvoicing;
using CashierPos.Zatca;

namespace CashierPos.Tests;

/// <summary>Runs only when ZATCA_SANDBOX=1: these tests call ZATCA's public developer portal over the internet.</summary>
public sealed class ZatcaSandboxFactAttribute : FactAttribute
{
    public ZatcaSandboxFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("ZATCA_SANDBOX") != "1")
            Skip = "Set ZATCA_SANDBOX=1 to call the ZATCA developer portal.";
    }
}

public class ZatcaOnboardingTests
{
    /// <summary>ZATCA's published test taxpayer for the developer portal.</summary>
    private static readonly EInvoicingSettings SandboxSeller = new()
    {
        Country = "SA",
        SellerName = "Test Retail Company",
        VatNumber = "399999999900003",
        CrNumber = "1010010000",
        Street = "Prince Sultan",
        BuildingNumber = "2322",
        District = "Al-Murabba",
        City = "Riyadh",
        PostalCode = "23333",
    };

    /// <summary>The developer portal accepts this fixed OTP.</summary>
    private const string SandboxOtp = "123345";

    [Fact]
    public void Csr_carries_the_egs_details_and_is_signed_by_the_key()
    {
        using var key = ZatcaCsr.CreateKey();
        var pem = ZatcaCsr.Create(new ZatcaCsrRequest("CashierPos-D01", "1-CashierPos|2-1.0|3-D01", "399999999900003",
            "Riyadh Branch", "Test Retail Company", "0100", "2322 Prince Sultan, Riyadh", "Retail"), key, ZatcaEnvironment.Sandbox);

        Assert.StartsWith("-----BEGIN CERTIFICATE REQUEST-----", pem);
        var request = CertificateRequest.LoadSigningRequestPem(pem, HashAlgorithmName.SHA256,
            CertificateRequestLoadOptions.UnsafeLoadCertificateExtensions);

        Assert.Equal("C=SA, OU=Riyadh Branch, O=Test Retail Company, CN=CashierPos-D01", request.SubjectName.Name);
        Assert.Equal("1.2.840.10045.2.1", request.PublicKey.Oid.Value); // EC public key

        var template = request.CertificateExtensions.Single(e => e.Oid!.Value == "1.3.6.1.4.1.311.20.2");
        Assert.Equal("TSTZATCA-Code-Signing",
            AsnDecoder.ReadCharacterString(template.RawData, AsnEncodingRules.DER, UniversalTagNumber.PrintableString, out _));

        // subjectAltName → directoryName → the EGS attributes.
        var san = request.CertificateExtensions.Single(e => e.Oid!.Value == "2.5.29.17");
        var names = new AsnReader(san.RawData, AsnEncodingRules.DER).ReadSequence();
        var dirName = names.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true));
        var dn = new X500DistinguishedName(dirName.ReadEncodedValue().ToArray());
        var text = dn.Format(multiLine: true);
        Assert.Contains("1-CashierPos|2-1.0|3-D01", text);
        Assert.Contains("399999999900003", text);
        Assert.Contains("0100", text);
        Assert.Contains("Retail", text);

        // The request is signed by the terminal key on secp256k1.
        using var publicKey = request.PublicKey.GetECDsaPublicKey()!;
        Assert.Equal(key.ExportParameters(false).Q.X, publicKey.ExportParameters(false).Q.X);
    }

    [Fact]
    public void Debit_note_uses_type_383_and_refers_to_the_invoice()
    {
        var doc = ZatcaOnboarding.Sample(EInvoiceKind.SimplifiedDebitNote, 3, ZatcaConstants.InitialPreviousHash);
        var xml = ZatcaInvoiceGenerator.Generate(doc, SandboxSeller, key: null).Xml;

        Assert.Contains("<cbc:InvoiceTypeCode name=\"0200000\">383</cbc:InvoiceTypeCode>", xml);
        Assert.Contains("<cbc:ID>CC-001</cbc:ID>", xml);
        Assert.Contains("<cbc:InstructionNote>Price adjustment</cbc:InstructionNote>", xml);
    }

    /// <summary>The full onboarding against ZATCA's developer portal: the real test of our XML, hash and signature.</summary>
    [ZatcaSandboxFact]
    public async Task Sandbox_onboarding_passes_compliance_and_issues_a_production_csid()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var client = new ZatcaClient(http, ZatcaEnvironment.Sandbox);

        var result = await ZatcaOnboarding.RunAsync(client,
            new ZatcaOnboardingRequest(SandboxSeller, "T01", SandboxOtp, ZatcaEnvironment.Sandbox));
        using var key = result.Key;

        Assert.Equal(3, result.Checks.Count);
        Assert.All(result.Checks, c => Assert.True(c.Accepted, string.Join(" | ", c.Errors)));
        foreach (var check in result.Checks)
            Console.WriteLine($"compliance {check.HttpStatus} {check.Status}: {string.Join(" | ", check.Warnings)}");

        using var production = result.Production.LoadCertificate();
        Console.WriteLine($"production CSID: {production.Subject} / issuer {production.Issuer}");
        Assert.False(string.IsNullOrEmpty(result.Production.Secret));

        // The unit must be able to sign with what it installs: the signing certificate carries its own key.
        Assert.True(ZatcaOnboarding.Matches(result.Signing, key));
        using var signer = ECDsa.Create();
        signer.ImportECPrivateKey(key.ExportECPrivateKey(), out _);
        using var signingKey = new ZatcaSigningKey(signer, result.Signing.LoadCertificate());
        var doc = ZatcaOnboarding.Sample(EInvoiceKind.SimplifiedInvoice, 1, ZatcaConstants.InitialPreviousHash);
        Assert.True(ZatcaInvoiceGenerator.Generate(doc, SandboxSeller, signingKey).Signed);
    }

    /// <summary>Dumps the raw sandbox answers for one signed invoice; useful when a compliance check fails.</summary>
    [ZatcaSandboxFact]
    public async Task Sandbox_compliance_check_reports_its_messages()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var client = new ZatcaClient(http, ZatcaEnvironment.Sandbox);

        using var key = ZatcaCsr.CreateKey();
        var csr = ZatcaCsr.Create(new ZatcaCsrRequest("CashierPos-T02", $"1-CashierPos|2-1.0|3-T02-{Guid.NewGuid():N}",
            SandboxSeller.VatNumber, "Riyadh", SandboxSeller.SellerName, "0100", "2322 Prince Sultan, Riyadh", "Retail"),
            key, ZatcaEnvironment.Sandbox);
        var compliance = await client.ComplianceCsidAsync(csr, SandboxOtp);
        using var cert = compliance.LoadCertificate();
        Console.WriteLine($"compliance CSID {compliance.RequestId}: {cert.Subject} / issuer {cert.Issuer}");

        using var signer = ECDsa.Create();
        signer.ImportECPrivateKey(key.ExportECPrivateKey(), out _);
        using var signingKey = new ZatcaSigningKey(signer, X509CertificateLoader.LoadCertificate(cert.RawData));
        var doc = ZatcaOnboarding.Sample(EInvoiceKind.SimplifiedInvoice, 1, ZatcaConstants.InitialPreviousHash);
        var issued = ZatcaInvoiceGenerator.Generate(doc, SandboxSeller, signingKey);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "zatca-sandbox-invoice.xml"), issued.Xml, new UTF8Encoding(false));

        var result = await client.ComplianceCheckAsync(compliance, issued.Hash, doc.Uuid, issued.Xml);
        Console.WriteLine($"{result.HttpStatus} {result.Status}");
        foreach (var m in result.Errors.Concat(result.Warnings)) Console.WriteLine(m);
        Assert.True(result.Accepted, string.Join(" | ", result.Errors));
    }
}
