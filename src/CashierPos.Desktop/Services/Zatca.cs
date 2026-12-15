using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CashierPos.Desktop.Data;
using CashierPos.Domain.EInvoicing;
using CashierPos.Domain.Sales;
using CashierPos.Zatca;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Desktop.Services;

/// <summary>
/// This till as a ZATCA e-invoicing unit (EGS). Each till keeps its own invoice counter (ICV) and hash chain (PIH),
/// and — once registered with ZATCA — its own private key and certificate. Invoices are issued here, offline if needed,
/// in the same transaction as the sale; the server reports them to ZATCA later.
/// </summary>
public static class ZatcaTerminal
{
    private const string CounterName = "zatca-icv";
    private const string PreviousHashKey = "Zatca.PreviousHash";
    private const string PrivateKeyKey = "Zatca.PrivateKey";
    private const string CertificateKey = "Zatca.Certificate";
    private const string EnvironmentKey = "Zatca.Environment";
    private const string TokenKey = "Zatca.CsidToken";
    private const string SecretKey = "Zatca.CsidSecret";
    private const string ComplianceKey = "Zatca.ComplianceCsid";
    private const string RegisteredAtKey = "Zatca.RegisteredAt";

    /// <summary>One client for all ZATCA calls from this till (onboarding now, reporting later).</summary>
    public static HttpClient Http { get; } = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Extra entropy for DPAPI, so other software on the PC cannot unprotect the key by accident.</summary>
    private static readonly byte[] Entropy = "CashierPos.Zatca.EGS"u8.ToArray();

    /// <summary>Builds, chains and (when a certificate is installed) signs the e-invoice. Call inside the sale's transaction.</summary>
    public static async Task<EInvoiceDocument> IssueAsync(LocalDbContext db, Invoice invoice, EInvoicingSettings seller, Func<Guid, string> unitOf)
    {
        var counter = await db.NextAsync(CounterName);
        var pihRow = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == PreviousHashKey);
        var previousHash = string.IsNullOrEmpty(pihRow?.Value) ? ZatcaConstants.InitialPreviousHash : pihRow.Value;

        using var key = await LoadSigningKeyAsync(db);
        var document = ZatcaMapping.ToDocument(invoice, Guid.NewGuid(), counter, previousHash, unitOf);
        var result = ZatcaInvoiceGenerator.Generate(document, seller, key);

        if (pihRow is null) db.AppSettings.Add(new AppSetting { Key = PreviousHashKey, Value = result.Hash });
        else pihRow.Value = result.Hash;

        var record = new EInvoiceDocument
        {
            InvoiceId = invoice.Id,
            InvoiceNumber = invoice.Number,
            TerminalCode = invoice.TerminalCode,
            Uuid = document.Uuid,
            Counter = counter,
            PreviousHash = previousHash,
            Hash = result.Hash,
            Qr = result.Qr,
            Xml = result.Xml,
            Signed = result.Signed,
            Kind = document.Kind,
            Status = result.Signed ? EInvoiceStatus.Pending : EInvoiceStatus.NotSigned,
        };
        db.EInvoiceDocuments.Add(record);
        return record;
    }

    /// <summary>Synchronous on purpose: called while printing on the UI thread.</summary>
    public static EInvoiceDocument? Find(Guid invoiceId)
    {
        using var db = LocalDbContext.Create();
        return db.EInvoiceDocuments.AsNoTracking().FirstOrDefault(d => d.InvoiceId == invoiceId);
    }

    /// <summary>The terminal's ZATCA key and certificate, or null while the till is not registered with ZATCA.</summary>
    public static async Task<ZatcaSigningKey?> LoadSigningKeyAsync(LocalDbContext db)
    {
        var values = await db.AppSettings.Where(s => s.Key == PrivateKeyKey || s.Key == CertificateKey).ToDictionaryAsync(s => s.Key, s => s.Value);
        if (!values.TryGetValue(PrivateKeyKey, out var protectedKey) || !values.TryGetValue(CertificateKey, out var certificate)
            || protectedKey.Length == 0 || certificate.Length == 0)
            return null;

        var pkcs8 = ProtectedData.Unprotect(Convert.FromBase64String(protectedKey), Entropy, DataProtectionScope.LocalMachine);
        var key = ECDsa.Create();
        try
        {
            key.ImportPkcs8PrivateKey(pkcs8, out _);
            return new ZatcaSigningKey(key, X509CertificateLoader.LoadCertificate(Convert.FromBase64String(certificate)));
        }
        catch
        {
            key.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    /// <summary>Stores the key (DPAPI-encrypted, machine scope: any Windows user of this till can sell) and its certificate.</summary>
    public static async Task SaveSigningKeyAsync(LocalDbContext db, ECDsa key, X509Certificate2 certificate)
    {
        var pkcs8 = key.ExportPkcs8PrivateKey();
        try
        {
            await SetAsync(db, PrivateKeyKey, Convert.ToBase64String(ProtectedData.Protect(pkcs8, Entropy, DataProtectionScope.LocalMachine)));
            await SetAsync(db, CertificateKey, Convert.ToBase64String(certificate.RawData));
            await db.SaveChangesAsync();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs8);
        }
    }

    /// <summary>
    /// Installs the result of a successful onboarding: the new key and production certificate (used for signing from the next
    /// sale on) and the API credentials for reporting. The invoice counter and hash chain carry on unchanged.
    /// </summary>
    public static async Task RegisterAsync(LocalDbContext db, ZatcaOnboardingResult result)
    {
        using var certificate = result.Signing.LoadCertificate();
        await SetAsync(db, EnvironmentKey, result.Environment.ToString());
        await SetAsync(db, TokenKey, result.Production.BinarySecurityToken);
        await SetAsync(db, SecretKey, Protect(result.Production.Secret));
        await SetAsync(db, ComplianceKey, Protect($"{result.Compliance.RequestId}\n{result.Compliance.BinarySecurityToken}\n{result.Compliance.Secret}"));
        await SetAsync(db, RegisteredAtKey, DateTimeOffset.UtcNow.ToString("O"));
        await SaveSigningKeyAsync(db, result.Key, certificate); // saves everything in one go
    }

    /// <summary>The production CSID this till reports with, or null when it is not registered.</summary>
    public static async Task<ZatcaCsid?> LoadCsidAsync(LocalDbContext db)
    {
        var values = await db.AppSettings.Where(s => s.Key == TokenKey || s.Key == SecretKey).ToDictionaryAsync(s => s.Key, s => s.Value);
        return values.TryGetValue(TokenKey, out var token) && values.TryGetValue(SecretKey, out var secret) && token.Length > 0
            ? new ZatcaCsid("", token, Unprotect(secret))
            : null;
    }

    public sealed record Registration(ZatcaEnvironment Environment, string CommonName, DateTime ValidUntil, DateTimeOffset? RegisteredAt);

    /// <summary>What this till is registered as, or null.</summary>
    public static async Task<Registration?> RegistrationAsync(LocalDbContext db)
    {
        var values = await db.AppSettings.Where(s => s.Key == CertificateKey || s.Key == EnvironmentKey || s.Key == RegisteredAtKey)
            .ToDictionaryAsync(s => s.Key, s => s.Value);
        if (!values.TryGetValue(CertificateKey, out var raw) || raw.Length == 0) return null;

        using var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(raw));
        var environment = values.TryGetValue(EnvironmentKey, out var env) && Enum.TryParse<ZatcaEnvironment>(env, out var e) ? e : ZatcaEnvironment.Sandbox;
        DateTimeOffset? at = values.TryGetValue(RegisteredAtKey, out var when) && DateTimeOffset.TryParse(when, out var t) ? t : null;
        return new Registration(environment, certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false), certificate.NotAfter, at);
    }

    private static string Protect(string value) =>
        Convert.ToBase64String(ProtectedData.Protect(System.Text.Encoding.UTF8.GetBytes(value), Entropy, DataProtectionScope.LocalMachine));

    private static string Unprotect(string value) =>
        System.Text.Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.LocalMachine));

    private static async Task SetAsync(LocalDbContext db, string key, string value)
    {
        var row = await db.AppSettings.FirstOrDefaultAsync(s => s.Key == key);
        if (row is null) db.AppSettings.Add(new AppSetting { Key = key, Value = value });
        else row.Value = value;
    }
}

/// <summary>
/// EnsureCreated never changes an existing terminal.db; tables and columns added in later versions are created here
/// with idempotent SQL on every start.
/// </summary>
public static class LocalSchemaUpgrade
{
    public static async Task ApplyAsync(LocalDbContext db)
    {
        var hasColumn = await db.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM pragma_table_info('StoreSettings') WHERE name = 'EInvoicing'")
            .SingleAsync();
        if (hasColumn == 0)
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"StoreSettings\" ADD COLUMN \"EInvoicing\" TEXT NULL;");

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "EInvoiceDocuments" (
                "InvoiceId" TEXT NOT NULL CONSTRAINT "PK_EInvoiceDocuments" PRIMARY KEY,
                "InvoiceNumber" TEXT NOT NULL,
                "TerminalCode" TEXT NOT NULL,
                "Uuid" TEXT NOT NULL,
                "Counter" INTEGER NOT NULL,
                "PreviousHash" TEXT NOT NULL,
                "Hash" TEXT NOT NULL,
                "Qr" TEXT NOT NULL,
                "Xml" TEXT NOT NULL,
                "Signed" INTEGER NOT NULL,
                "Kind" INTEGER NOT NULL,
                "Status" INTEGER NOT NULL,
                "Messages" TEXT NULL,
                "CreatedAt" INTEGER NOT NULL,
                "SubmittedAt" INTEGER NULL);
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_EInvoiceDocuments_TerminalCode_Counter" ON "EInvoiceDocuments" ("TerminalCode", "Counter");
            """);
    }
}
