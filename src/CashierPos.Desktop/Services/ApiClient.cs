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

// Mirrors of the API's catalog request/response records (the desktop does not reference the API project).
public sealed record CategoryItem(Guid Id, string Name, string DisplayName, Guid? ParentId, List<CashierPos.Domain.Common.Translation> Translations, bool IsActive);

public sealed record SaveCategoryBody(string Name, List<CashierPos.Domain.Common.Translation>? Translations, Guid? ParentId = null, bool IsActive = true);

/// <summary>
/// Same shape as the API's SaveProductRequest. A PUT overwrites every field, so when editing, fields this screen does not
/// show (scale code, size, colour…) must be copied from the existing product.
/// </summary>
public sealed record SaveProductBody(
    string Sku, string Name, List<CashierPos.Domain.Common.Translation>? Translations, Guid? CategoryId, string Unit,
    decimal Price, decimal Cost, decimal? TaxRate, bool TrackStock, decimal ReorderLevel, bool IsActive, bool IsWeighed,
    string? ScaleCode = null, bool TrackExpiry = false, Guid? ParentProductId = null, string? Size = null, string? Color = null,
    string? PartNumber = null, string? Compatibility = null, bool TrackSerial = false, int WarrantyMonths = 0,
    List<string>? Barcodes = null);

public sealed record BarcodeResult(string Code);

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

    // ----- Catalog management (online only, needs the catalog.manage permission) -----

    public Task<List<ProductDto>> GetProductsAsync(string? search, CancellationToken ct = default) =>
        SendAsync<List<ProductDto>>(HttpMethod.Get,
            $"api/products?activeOnly=false&pageSize=200&search={Uri.EscapeDataString(search?.Trim() ?? "")}", null, ct);

    public Task<List<CategoryItem>> GetCategoriesAsync(CancellationToken ct = default) =>
        SendAsync<List<CategoryItem>>(HttpMethod.Get, "api/categories", null, ct);

    public Task<CategoryItem> CreateCategoryAsync(SaveCategoryBody body, CancellationToken ct = default) =>
        SendAsync<CategoryItem>(HttpMethod.Post, "api/categories", body, ct);

    public Task<ProductDto> CreateProductAsync(SaveProductBody body, CancellationToken ct = default) =>
        SendAsync<ProductDto>(HttpMethod.Post, "api/products", body, ct);

    public Task<ProductDto> UpdateProductAsync(Guid id, SaveProductBody body, CancellationToken ct = default) =>
        SendAsync<ProductDto>(HttpMethod.Put, $"api/products/{id}", body, ct);

    public Task<BarcodeResult> AddBarcodeAsync(Guid productId, string code, CancellationToken ct = default) =>
        SendAsync<BarcodeResult>(HttpMethod.Post, $"api/products/{productId}/barcodes", new { code }, ct);

    public Task<BarcodeResult> GenerateBarcodeAsync(Guid productId, CancellationToken ct = default) =>
        SendAsync<BarcodeResult>(HttpMethod.Post, $"api/products/{productId}/barcodes/generate", null, ct);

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
