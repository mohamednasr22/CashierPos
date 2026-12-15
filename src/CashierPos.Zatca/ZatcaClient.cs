using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CashierPos.Zatca;

/// <summary>
/// A CSID (cryptographic stamp identifier) issued by ZATCA: the terminal's certificate plus the API credentials that go with it.
/// <see cref="BinarySecurityToken"/> is base64 of the certificate's base64 text and doubles as the API user name;
/// <see cref="Secret"/> is the password.
/// </summary>
public sealed record ZatcaCsid(string RequestId, string BinarySecurityToken, string Secret)
{
    public X509Certificate2 LoadCertificate() =>
        X509CertificateLoader.LoadCertificate(Convert.FromBase64String(Encoding.UTF8.GetString(Convert.FromBase64String(BinarySecurityToken))));
}

/// <summary>One error, warning or info message from ZATCA's validator.</summary>
public sealed record ZatcaMessage(string Type, string Code, string Category, string Message)
{
    public override string ToString() => $"{Type} {Code}: {Message}";
}

/// <summary>ZATCA's answer to a reported, cleared or compliance-checked invoice.</summary>
/// <param name="HttpStatus">200 accepted, 202 accepted with warnings, 400 rejected.</param>
/// <param name="Status">REPORTED / NOT_REPORTED / CLEARED / NOT_CLEARED (or the validation status when neither is given).</param>
/// <param name="ClearedInvoice">For clearance: the invoice as ZATCA stamped it (base64 XML).</param>
public sealed record ZatcaSubmission(
    int HttpStatus,
    string Status,
    IReadOnlyList<ZatcaMessage> Errors,
    IReadOnlyList<ZatcaMessage> Warnings,
    string? ClearedInvoice)
{
    public bool Accepted => HttpStatus is 200 or 202 && Errors.Count == 0;
}

public sealed class ZatcaApiException(HttpStatusCode status, string body)
    : Exception($"ZATCA returned {(int)status} {status}: {Shorten(body)}")
{
    public HttpStatusCode Status { get; } = status;
    public string Body { get; } = body;

    private static string Shorten(string body) => body.Length <= 500 ? body : body[..500] + "…";
}

/// <summary>Calls the ZATCA Fatoora e-invoicing API (V2): onboarding (CSIDs), compliance checks, reporting and clearance.</summary>
public sealed class ZatcaClient(HttpClient http, ZatcaEnvironment environment)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public ZatcaEnvironment Environment { get; } = environment;

    public static Uri BaseAddress(ZatcaEnvironment environment) => new(environment switch
    {
        ZatcaEnvironment.Sandbox => "https://gw-fatoora.zatca.gov.sa/e-invoicing/developer-portal/",
        ZatcaEnvironment.Simulation => "https://gw-fatoora.zatca.gov.sa/e-invoicing/simulation/",
        _ => "https://gw-fatoora.zatca.gov.sa/e-invoicing/core/",
    });

    /// <summary>Step 1 of onboarding: send the CSR with the OTP from the Fatoora portal; ZATCA returns a compliance CSID.</summary>
    public async Task<ZatcaCsid> ComplianceCsidAsync(string csrPem, string otp, CancellationToken ct = default)
    {
        using var request = Request(HttpMethod.Post, "compliance", new { csr = Convert.ToBase64String(Encoding.UTF8.GetBytes(csrPem)) });
        request.Headers.Add("OTP", otp);
        return await CsidAsync(request, ct);
    }

    /// <summary>Step 2: check one sample invoice of each type the terminal will issue, signed with the compliance CSID.</summary>
    public Task<ZatcaSubmission> ComplianceCheckAsync(ZatcaCsid compliance, string invoiceHash, Guid uuid, string xml, CancellationToken ct = default) =>
        SubmitAsync(compliance, "compliance/invoices", invoiceHash, uuid, xml, clearanceStatus: null, ct);

    /// <summary>Step 3: exchange the compliance CSID for the production CSID used to sign and report real invoices.</summary>
    public async Task<ZatcaCsid> ProductionCsidAsync(ZatcaCsid compliance, CancellationToken ct = default)
    {
        using var request = Request(HttpMethod.Post, "production/csids", new { compliance_request_id = compliance.RequestId });
        Authorize(request, compliance);
        return await CsidAsync(request, ct);
    }

    /// <summary>Simplified (B2C) invoices and their notes: report within 24 hours of issuing.</summary>
    public Task<ZatcaSubmission> ReportAsync(ZatcaCsid production, string invoiceHash, Guid uuid, string xml, CancellationToken ct = default) =>
        SubmitAsync(production, "invoices/reporting/single", invoiceHash, uuid, xml, clearanceStatus: "0", ct);

    /// <summary>Standard (B2B) invoices: must be cleared by ZATCA before they are given to the buyer.</summary>
    public Task<ZatcaSubmission> ClearAsync(ZatcaCsid production, string invoiceHash, Guid uuid, string xml, CancellationToken ct = default) =>
        SubmitAsync(production, "invoices/clearance/single", invoiceHash, uuid, xml, clearanceStatus: "1", ct);

    private async Task<ZatcaSubmission> SubmitAsync(ZatcaCsid csid, string path, string invoiceHash, Guid uuid, string xml,
        string? clearanceStatus, CancellationToken ct)
    {
        var body = new { invoiceHash, uuid = uuid.ToString("D"), invoice = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml)) };
        using var request = Request(HttpMethod.Post, path, body);
        Authorize(request, csid);
        if (clearanceStatus is not null) request.Headers.Add("Clearance-Status", clearanceStatus);

        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        // 400 is a rejected invoice and still carries the validation results; anything else non-2xx is a call failure.
        if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.BadRequest)
            throw new ZatcaApiException(response.StatusCode, text);

        var result = Parse<SubmissionBody>(text, response.StatusCode);
        var validation = result.ValidationResults;
        return new ZatcaSubmission(
            (int)response.StatusCode,
            result.ReportingStatus ?? result.ClearanceStatus ?? validation?.Status ?? "",
            Messages(validation?.ErrorMessages),
            Messages(validation?.WarningMessages),
            result.ClearedInvoice);
    }

    private async Task<ZatcaCsid> CsidAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new ZatcaApiException(response.StatusCode, text);

        var body = Parse<CsidBody>(text, response.StatusCode);
        if (string.IsNullOrEmpty(body.BinarySecurityToken) || string.IsNullOrEmpty(body.Secret))
            throw new ZatcaApiException(response.StatusCode, text);
        return new ZatcaCsid(body.RequestId?.ToString() ?? "", body.BinarySecurityToken, body.Secret);
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object body)
    {
        var request = new HttpRequestMessage(method, new Uri(BaseAddress(Environment), path))
        {
            Content = JsonContent.Create(body, options: Json),
        };
        request.Headers.Add("Accept-Version", "V2");
        request.Headers.Add("Accept-Language", "en");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return request;
    }

    private static void Authorize(HttpRequestMessage request, ZatcaCsid csid) =>
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{csid.BinarySecurityToken}:{csid.Secret}")));

    private static T Parse<T>(string text, HttpStatusCode status)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, Json) ?? throw new ZatcaApiException(status, text);
        }
        catch (JsonException)
        {
            throw new ZatcaApiException(status, text);
        }
    }

    private static List<ZatcaMessage> Messages(List<MessageBody>? list) =>
        list?.Select(m => new ZatcaMessage(m.Type ?? "", m.Code ?? "", m.Category ?? "", m.Message ?? "")).ToList() ?? [];

    private sealed record CsidBody(
        [property: JsonPropertyName("requestID")] JsonElement? RequestId,
        string? BinarySecurityToken,
        string? Secret);

    private sealed record SubmissionBody(
        ValidationBody? ValidationResults,
        string? ReportingStatus,
        string? ClearanceStatus,
        string? ClearedInvoice);

    private sealed record ValidationBody(
        List<MessageBody>? InfoMessages,
        List<MessageBody>? WarningMessages,
        List<MessageBody>? ErrorMessages,
        string? Status);

    private sealed record MessageBody(string? Type, string? Code, string? Category, string? Message);
}
