using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CashierPos.Domain.EInvoicing;

namespace CashierPos.Zatca;

/// <summary>Details of one onboarding run: which unit, on which ZATCA platform, with which one-time password.</summary>
/// <param name="TerminalCode">The till's code; becomes part of the unit's name and serial number.</param>
/// <param name="Otp">One-time password from the Fatoora portal (valid for one hour). Fixed in the developer sandbox.</param>
/// <param name="BranchName">Organization unit in the certificate; the city is used when empty.</param>
public sealed record ZatcaOnboardingRequest(
    EInvoicingSettings Seller,
    string TerminalCode,
    string Otp,
    ZatcaEnvironment Environment,
    string? BranchName = null,
    string Industry = "Retail",
    string SolutionName = "CashierPos",
    string SolutionVersion = "1.0");

/// <summary>
/// A registered unit: its new private key, the production CSID it reports with and the CSID whose certificate it signs with.
/// The caller owns <see cref="Key"/> and must store it securely.
/// </summary>
/// <param name="Signing">
/// Normally the production CSID. The developer sandbox hands out a fixed sample production certificate that does not belong
/// to the unit's key, so there the compliance certificate (issued for the key) is used for signing instead.
/// </param>
public sealed record ZatcaOnboardingResult(
    ZatcaEnvironment Environment,
    ECDsa Key,
    ZatcaCsid Compliance,
    ZatcaCsid Production,
    ZatcaCsid Signing,
    string CommonName,
    IReadOnlyList<ZatcaSubmission> Checks);

/// <summary>Thrown when ZATCA rejects one of the compliance sample invoices; carries its messages.</summary>
public sealed class ZatcaComplianceException(string document, ZatcaSubmission result)
    : Exception($"ZATCA rejected the compliance {document}: " + string.Join(" | ", result.Errors.Concat(result.Warnings)))
{
    public string Document { get; } = document;
    public ZatcaSubmission Result { get; } = result;
}

/// <summary>
/// Registers one till with ZATCA as an e-invoicing unit (EGS): new key → CSR → compliance CSID (with the portal OTP) →
/// one signed sample of each document type it will issue → production CSID.
/// The samples use their own counter and hash chain; the till's real chain is not touched.
/// </summary>
public static class ZatcaOnboarding
{
    /// <summary>Simplified (B2C) invoices and notes only: the till sells to walk-in customers.</summary>
    public const string InvoiceTypes = "0100";

    public static async Task<ZatcaOnboardingResult> RunAsync(ZatcaClient client, ZatcaOnboardingRequest request,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var seller = request.Seller;
        var errors = ZatcaMapping.Validate(seller);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors), nameof(request));

        var key = ZatcaCsr.CreateKey();
        try
        {
            var commonName = $"{request.SolutionName}-{request.TerminalCode}";
            var csr = ZatcaCsr.Create(new ZatcaCsrRequest(
                commonName,
                $"1-{request.SolutionName}|2-{request.SolutionVersion}|3-{request.TerminalCode}-{Guid.NewGuid():N}",
                seller.VatNumber,
                string.IsNullOrWhiteSpace(request.BranchName) ? seller.City : request.BranchName,
                seller.SellerName,
                InvoiceTypes,
                $"{seller.BuildingNumber} {seller.Street}, {seller.District}, {seller.City}",
                request.Industry), key, client.Environment);

            progress?.Report("compliance-csid");
            var compliance = await client.ComplianceCsidAsync(csr, request.Otp, ct);

            var checks = new List<ZatcaSubmission>();
            using (var certificate = compliance.LoadCertificate())
            using (var signer = ECDsa.Create())
            {
                // Sign with a copy of the key: ZatcaSigningKey disposes what it is given.
                signer.ImportECPrivateKey(key.ExportECPrivateKey(), out _);
                var signingKey = new ZatcaSigningKey(signer, certificate);
                var previousHash = ZatcaConstants.InitialPreviousHash;
                long counter = 0;
                foreach (var (kind, label) in new[]
                         {
                             (EInvoiceKind.SimplifiedInvoice, "invoice"),
                             (EInvoiceKind.SimplifiedCreditNote, "credit note"),
                             (EInvoiceKind.SimplifiedDebitNote, "debit note"),
                         })
                {
                    progress?.Report("compliance-" + label);
                    var doc = Sample(kind, ++counter, previousHash);
                    var issued = ZatcaInvoiceGenerator.Generate(doc, seller, signingKey);
                    var result = await client.ComplianceCheckAsync(compliance, issued.Hash, doc.Uuid, issued.Xml, ct);
                    if (!result.Accepted) throw new ZatcaComplianceException(label, result);
                    checks.Add(result);
                    previousHash = issued.Hash;
                }
            }

            progress?.Report("production-csid");
            var production = await client.ProductionCsidAsync(compliance, ct);
            var signing = Matches(production, key) ? production
                : client.Environment == ZatcaEnvironment.Sandbox && Matches(compliance, key) ? compliance
                : throw new InvalidOperationException("The certificate ZATCA issued does not match this unit's key.");
            return new ZatcaOnboardingResult(client.Environment, key, compliance, production, signing, commonName, checks);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>True when the CSID's certificate carries this key's public key.</summary>
    internal static bool Matches(ZatcaCsid csid, ECDsa key)
    {
        using var certificate = csid.LoadCertificate();
        using var publicKey = certificate.GetECDsaPublicKey();
        return publicKey is not null
               && publicKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(key.ExportSubjectPublicKeyInfo());
    }

    /// <summary>A small sample document: one item at 15% VAT, paid in cash. Notes refer to the sample invoice.</summary>
    internal static ZatcaDocument Sample(EInvoiceKind kind, long counter, string previousHash)
    {
        var note = kind is not EInvoiceKind.SimplifiedInvoice and not EInvoiceKind.StandardInvoice;
        return new ZatcaDocument(
            $"CC-{counter:000}",
            Guid.NewGuid(),
            counter,
            previousHash,
            DateTimeOffset.UtcNow,
            kind,
            [new ZatcaLine("Compliance check item", 1, "pcs", 100.00m, 15m, 15.00m)],
            "10",
            OriginalInvoiceNumber: note ? "CC-001" : null,
            ReturnReason: kind switch
            {
                EInvoiceKind.SimplifiedCreditNote or EInvoiceKind.StandardCreditNote => "Return of goods",
                EInvoiceKind.SimplifiedDebitNote or EInvoiceKind.StandardDebitNote => "Price adjustment",
                _ => null,
            });
    }
}
