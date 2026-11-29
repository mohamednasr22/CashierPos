using CashierPos.Application.Contracts;
using CashierPos.Desktop.Data;
using CashierPos.Domain.Barcodes;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Promotions;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;
using CashierPos.Domain.Settings;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Desktop.Services;

// ---------- UI abstractions (implemented by the WPF layer) ----------

public sealed record PaymentInput(PaymentMethod Method, decimal Amount);

public interface IDialogService
{
    string? Prompt(string title, string message, string initial = "", bool password = false);
    IReadOnlyList<PaymentInput>? Payment(decimal total);
    bool Confirm(string message);
    void Info(string message);
    void Error(string message);
}

public interface IPrintService
{
    void Receipt(Invoice invoice, StoreSettings settings);
    void KitchenTicket(KitchenTicketDto ticket, StoreSettings settings);
    void ShiftReport(ShiftReportDto report, StoreSettings settings, bool closing);
}

// ---------- Terminal configuration ----------

/// <summary>Settings that belong to this till, kept in the local database.</summary>
public sealed class TerminalConfig
{
    public string ServerUrl { get; set; } = "https://localhost:7150";
    public string TerminalCode { get; set; } = "";
    public string Culture { get; set; } = "ar";
    public string ReceiptPrinter { get; set; } = "";
    public string KitchenPrinter { get; set; } = "";
    public DateTimeOffset? LastCatalogSync { get; set; }

    public bool IsComplete => TerminalCode.Length > 0 && Uri.TryCreate(ServerUrl, UriKind.Absolute, out _);

    public static async Task<TerminalConfig> LoadAsync()
    {
        await using var db = LocalDbContext.Create();
        var values = await db.AppSettings.ToDictionaryAsync(s => s.Key, s => s.Value);
        var config = new TerminalConfig();
        if (values.TryGetValue(nameof(ServerUrl), out var url)) config.ServerUrl = url;
        if (values.TryGetValue(nameof(TerminalCode), out var code)) config.TerminalCode = code;
        if (values.TryGetValue(nameof(Culture), out var culture)) config.Culture = culture;
        if (values.TryGetValue(nameof(ReceiptPrinter), out var rp)) config.ReceiptPrinter = rp;
        if (values.TryGetValue(nameof(KitchenPrinter), out var kp)) config.KitchenPrinter = kp;
        if (values.TryGetValue(nameof(LastCatalogSync), out var ls) && DateTimeOffset.TryParse(ls, out var last)) config.LastCatalogSync = last;
        return config;
    }

    public async Task SaveAsync()
    {
        await using var db = LocalDbContext.Create();
        var pairs = new Dictionary<string, string>
        {
            [nameof(ServerUrl)] = ServerUrl,
            [nameof(TerminalCode)] = TerminalCode,
            [nameof(Culture)] = Culture,
            [nameof(ReceiptPrinter)] = ReceiptPrinter,
            [nameof(KitchenPrinter)] = KitchenPrinter,
            [nameof(LastCatalogSync)] = LastCatalogSync?.ToString("O") ?? "",
        };
        var existing = await db.AppSettings.ToListAsync();
        foreach (var (key, value) in pairs)
        {
            var row = existing.FirstOrDefault(s => s.Key == key);
            if (row is null) db.AppSettings.Add(new AppSetting { Key = key, Value = value });
            else row.Value = value;
        }
        await db.SaveChangesAsync();
    }
}

// ---------- Hashing (same format as the server) ----------

public static class Hashing
{
    private static readonly PasswordHasher<object> Hasher = new();
    private static readonly object Subject = new();

    public static string Hash(string value) => Hasher.HashPassword(Subject, value);

    public static bool Verify(string hash, string value)
    {
        try { return Hasher.VerifyHashedPassword(Subject, hash, value) != PasswordVerificationResult.Failed; }
        catch (FormatException) { return false; }
    }
}

// ---------- Catalog in memory ----------

/// <summary>Fast in-memory copy of the local catalog for scanning and the product grid. Reloaded after every catalog sync.</summary>
public sealed class CatalogCache
{
    private Dictionary<Guid, Product> products = [];
    private Dictionary<string, Product> byBarcode = new(StringComparer.Ordinal);

    public event Action? Changed;

    public StoreSettings Settings { get; private set; } = new();
    public IReadOnlyList<Category> Categories { get; private set; } = [];
    public IReadOnlyList<Product> Products => products.Values.Where(p => p.IsActive).OrderBy(p => p.Name).ToList();
    public IReadOnlyList<Promotion> Promotions { get; private set; } = [];

    public bool RestaurantEnabled => Settings.HasFeature(Features.Tables) || Settings.Profile == BusinessProfile.Restaurant;

    public async Task LoadAsync()
    {
        await using var db = LocalDbContext.Create();
        var list = await db.Products.AsNoTracking().Include(p => p.Barcodes).ToListAsync();
        products = list.ToDictionary(p => p.Id);
        byBarcode = new Dictionary<string, Product>(StringComparer.Ordinal);
        foreach (var p in list)
            foreach (var b in p.Barcodes)
                byBarcode.TryAdd(b.Code, p);

        Categories = (await db.Categories.AsNoTracking().ToListAsync()).Where(c => c.IsActive).OrderBy(c => c.Name).ToList();
        Promotions = await db.Promotions.AsNoTracking().ToListAsync();
        Settings = await db.StoreSettings.AsNoTracking().FirstOrDefaultAsync() ?? new StoreSettings();
        Changed?.Invoke();
    }

    public Product? Find(Guid id) => products.GetValueOrDefault(id);

    /// <summary>Normal barcode, or a scale label carrying weight/price (returns the quantity it encodes).</summary>
    public (Product Product, decimal? Quantity)? FindByBarcode(string code)
    {
        code = code.Trim();
        if (ScaleBarcode.TryParse(code, Settings.ScaleWeightPrefix, Settings.ScalePricePrefix, out var scale) && scale is not null)
        {
            var weighed = products.Values.FirstOrDefault(p => p.ScaleCode == scale.ItemCode);
            if (weighed is not null)
            {
                var qty = scale.WeightKg ?? (weighed.Price > 0 ? Math.Round(scale.Price!.Value / weighed.Price, 3) : 0m);
                return (weighed, qty);
            }
        }
        return byBarcode.TryGetValue(code, out var product) ? (product, null) : null;
    }

    public IEnumerable<Product> Search(string? text, Guid? categoryId)
    {
        var query = products.Values.Where(p => p.IsActive);
        if (categoryId is not null) query = query.Where(p => p.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var t = text.Trim();
            query = query.Where(p =>
                p.Name.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                p.Sku.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                (p.PartNumber?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false) ||
                p.Translations.Any(x => x.Value.Contains(t, StringComparison.OrdinalIgnoreCase)) ||
                p.Barcodes.Any(b => b.Code == t));
        }
        return query.OrderBy(p => p.Name);
    }
}

// ---------- Session & sign-in ----------

public sealed class Session
{
    public LocalUser? User { get; private set; }
    public bool SignedInOnline { get; private set; }

    public Guid UserId => User?.Id ?? Guid.Empty;
    public string UserName => User?.UserName ?? "";
    public string DisplayName => User?.DisplayName ?? "";

    public bool Has(string permission) => User?.Permissions.Contains(permission) ?? false;

    public void Start(LocalUser user, bool online) { User = user; SignedInOnline = online; }

    public void End() { User = null; SignedInOnline = false; }
}

public enum SignInResult { Online, Offline, WrongCredentials, NeedsOnlineFirst }

/// <summary>Signs in against the server when it is reachable; otherwise against the hash saved at the last online sign-in.</summary>
public sealed class AuthService(ApiClient api, Session session)
{
    public async Task<SignInResult> SignInAsync(string userName, string password)
    {
        userName = userName.Trim();
        try
        {
            var result = await api.LoginAsync(userName, password);
            await using var db = LocalDbContext.Create();
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == result.UserId);
            if (user is null)
            {
                var sameName = await db.Users.FirstOrDefaultAsync(u => u.UserName == result.UserName);
                if (sameName is not null) db.Users.Remove(sameName);
                user = new LocalUser { Id = result.UserId };
                db.Users.Add(user);
            }
            user.UserName = result.UserName;
            user.DisplayName = result.DisplayName;
            user.Role = result.Role;
            user.Permissions = result.Permissions;
            user.PreferredCulture = result.Culture;
            user.PasswordHash = Hashing.Hash(password);
            user.Token = result.Token;
            user.TokenExpiresAt = result.ExpiresAt;
            user.LastOnlineLogin = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();

            api.Token = result.Token;
            session.Start(user, online: true);
            return SignInResult.Online;
        }
        catch (ApiException ex) when (ex.Status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.BadRequest)
        {
            return SignInResult.WrongCredentials;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ApiException)
        {
            await using var db = LocalDbContext.Create();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserName == userName);
            if (user is null) return SignInResult.NeedsOnlineFirst;
            if (!Hashing.Verify(user.PasswordHash, password)) return SignInResult.WrongCredentials;

            api.Token = user.TokenExpiresAt > DateTimeOffset.UtcNow ? user.Token : null;
            session.Start(user, online: false);
            return SignInResult.Offline;
        }
    }

    public void SignOut()
    {
        session.End();
        api.Token = null;
    }
}

/// <summary>Checks a manager PIN against the PIN hashes synced from the server (works offline).</summary>
public sealed class ManagerApproval
{
    public async Task<string?> VerifyAsync(string pin)
    {
        await using var db = LocalDbContext.Create();
        var managers = await db.Managers.AsNoTracking().ToListAsync();
        return managers.FirstOrDefault(m => Hashing.Verify(m.PinHash, pin))?.DisplayName;
    }
}

// ---------- Helpers for local entities ----------

public static class LocalDbExtensions
{
    public static async Task<long> NextAsync(this LocalDbContext db, string counter)
    {
        var row = await db.Counters.FirstOrDefaultAsync(c => c.Name == counter);
        if (row is null)
        {
            row = new LocalCounter { Name = counter, Value = 0 };
            db.Counters.Add(row);
        }
        row.Value++;
        return row.Value;
    }

    public static void Enqueue(this LocalDbContext db, string kind, Guid entityId) =>
        db.Outbox.Add(new OutboxItem { Kind = kind, EntityId = entityId });
}
