using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CashierPos.Application.Contracts;

namespace CashierPos.Desktop.Services;

public sealed record LoginResult(
    string Token, DateTimeOffset ExpiresAt, Guid UserId, string UserName, string DisplayName,
    string Role, List<string> Permissions, string Culture);

/// <summary>The server answered with an error (wrong password, refused request…), as opposed to being unreachable.</summary>
public sealed class ApiException(HttpStatusCode status, string? code, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
    public string? Code { get; } = code;
}

/// <summary>HTTP client for the CashierPos API. Network failures surface as HttpRequestException / TaskCanceledException.</summary>
public sealed class ApiClient
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private string terminalCode = "T01";

    public string? Token { get; set; }

    public bool IsConfigured => http.BaseAddress is not null;

    public void Configure(string serverUrl, string terminal)
    {
        var url = serverUrl.Trim().TrimEnd('/') + "/";
        http.Dispose();
        http = new HttpClient { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(10) };
        terminalCode = terminal;
    }

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("", ct);
        return response.IsSuccessStatusCode;
    }

    public Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default) =>
        SendAsync<LoginResult>(HttpMethod.Post, "api/auth/login", new { userName, password }, ct);

    public Task<CatalogSnapshotDto> GetCatalogAsync(CancellationToken ct = default) =>
        SendAsync<CatalogSnapshotDto>(HttpMethod.Get, "api/sync/catalog", null, ct);

    public Task<SyncUploadResult> UploadAsync(SyncUploadRequest request, CancellationToken ct = default) =>
        SendAsync<SyncUploadResult>(HttpMethod.Post, "api/sync/upload", request, ct);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (!IsConfigured) throw new HttpRequestException("The server address is not set.");

        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-Terminal", terminalCode);
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue(Localization.Loc.Instance.Culture));
        if (Token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);

        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            string? code = null;
            var message = response.ReasonPhrase ?? response.StatusCode.ToString();
            try
            {
                using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (problem.RootElement.TryGetProperty("code", out var c)) code = c.GetString();
                if (problem.RootElement.TryGetProperty("title", out var t)) message = t.GetString() ?? message;
            }
            catch (JsonException)
            {
                // not a problem-details body
            }
            throw new ApiException(response.StatusCode, code, message);
        }

        return await response.Content.ReadFromJsonAsync<T>(Json, ct)
               ?? throw new ApiException(response.StatusCode, null, "Empty response.");
    }
}
