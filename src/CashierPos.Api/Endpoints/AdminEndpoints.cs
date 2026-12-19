using System.Security.Claims;
using CashierPos.Api.Security;
using CashierPos.Application.Abstractions;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Api.Endpoints;

public sealed record LoginRequest(string UserName, string Password);

public sealed record LoginResponse(
    string Token, DateTimeOffset ExpiresAt, Guid UserId, string UserName, string DisplayName,
    string Role, IReadOnlyList<string> Permissions, string Culture);

public sealed record UserDto(Guid Id, string UserName, string DisplayName, Guid RoleId, string? RoleName, string PreferredCulture, bool IsActive);

public sealed record CreateUserRequest(string UserName, string DisplayName, string Password, string? Pin, Guid RoleId, string PreferredCulture = "ar");

public sealed record UpdateUserRequest(string DisplayName, Guid RoleId, string PreferredCulture, bool IsActive, string? NewPassword = null, string? NewPin = null);

public sealed record RoleDto(Guid Id, string Name, IReadOnlyList<string> Permissions);

public sealed record SaveRoleRequest(string Name, List<string> Permissions);

public sealed record UpdateSettingsRequest(
    string StoreName, BusinessProfile Profile, List<string>? EnabledFeatures, string Currency, string DefaultCulture,
    bool PricesIncludeTax, decimal DefaultTaxRate, decimal MaxCashierDiscountPercent, bool AllowNegativeStock,
    string ScaleWeightPrefix, string ScalePricePrefix, string? ReceiptHeader, string? ReceiptFooter,
    CashierPos.Domain.EInvoicing.EInvoicingSettings? EInvoicing = null);

public static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)
    {
        // ----- Auth -----
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapPost("/login", async (LoginRequest request, HttpContext http, IPosDbContext db, IPasswordHashing hashing, JwtTokenService jwt, CancellationToken ct) =>
        {
            var ip = http.Connection.RemoteIpAddress?.ToString();
            var ua = http.Request.Headers.UserAgent.ToString();
            if (ua.Length > 200) ua = ua[..200];
            var terminal = new string((http.Request.Headers[CurrentUser.TerminalHeader].ToString() ?? "")
                .Where(char.IsAsciiLetterOrDigit).Take(16).ToArray()).ToUpperInvariant();
            if (terminal.Length == 0) terminal = "T01";

            var user = await db.Users.Include(u => u.Role)
                .FirstOrDefaultAsync(u => u.UserName == request.UserName && u.IsActive, ct);
            if (user?.Role is null || !hashing.Verify(user.PasswordHash, request.Password))
            {
                db.AddAnonymousAudit(request.UserName ?? "", terminal, "auth.login.failed",
                    nameof(AppUser), user?.Id, "invalid credentials", ip, ua);
                await db.SaveChangesAsync(ct);
                throw new DomainException(ErrorCodes.InvalidCredentials);
            }

            var (token, expiresAt) = jwt.Create(user, user.Role);
            db.AddAnonymousAudit(user.UserName, terminal, "auth.login", nameof(AppUser), user.Id,
                user.Role.Name, ip, ua);
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(new LoginResponse(token, expiresAt, user.Id, user.UserName, user.DisplayName,
                user.Role.Name, user.Role.Permissions, user.PreferredCulture));
        }).AllowAnonymous();

        auth.MapGet("/me", (ClaimsPrincipal principal) => TypedResults.Ok(new
        {
            UserId = principal.FindFirstValue(PosClaims.UserId),
            UserName = principal.FindFirstValue(PosClaims.Name),
            DisplayName = principal.FindFirstValue(PosClaims.DisplayName),
            Role = principal.FindFirstValue(PosClaims.Role),
            Permissions = principal.FindAll(PosClaims.Permission).Select(c => c.Value).ToList(),
        })).RequireAuthorization();

        // ----- Users & roles -----
        var users = api.MapGroup("/users").WithTags("Users").RequirePermission(Permissions.UsersManage);

        users.MapGet("/", async (IPosDbContext db, CancellationToken ct) =>
            TypedResults.Ok(await db.Users.AsNoTracking().Include(u => u.Role).OrderBy(u => u.UserName)
                .Select(u => new UserDto(u.Id, u.UserName, u.DisplayName, u.RoleId, u.Role!.Name, u.PreferredCulture, u.IsActive))
                .ToListAsync(ct)));

        users.MapPost("/", async (CreateUserRequest r, IPosDbContext db, IPasswordHashing hashing, ICurrentUser me, CancellationToken ct) =>
        {
            if (await db.Users.AnyAsync(u => u.UserName == r.UserName, ct)) throw new DomainException(ErrorCodes.DuplicateName, r.UserName);
            if (!await db.Roles.AnyAsync(x => x.Id == r.RoleId, ct)) throw new DomainException(ErrorCodes.NotFound, r.RoleId);
            var user = new AppUser
            {
                UserName = r.UserName.Trim(),
                DisplayName = r.DisplayName,
                PasswordHash = hashing.Hash(r.Password),
                PinHash = string.IsNullOrWhiteSpace(r.Pin) ? null : hashing.Hash(r.Pin),
                RoleId = r.RoleId,
                PreferredCulture = r.PreferredCulture,
            };
            db.Users.Add(user);
            db.AddAudit(me, "users.create", nameof(AppUser), user.Id, user.UserName);
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/users/{user.Id}", new UserDto(user.Id, user.UserName, user.DisplayName, user.RoleId, null, user.PreferredCulture, user.IsActive));
        });

        users.MapPut("/{id:guid}", async (Guid id, UpdateUserRequest r, IPosDbContext db, IPasswordHashing hashing, ICurrentUser me, CancellationToken ct) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new DomainException(ErrorCodes.NotFound, id);
            user.DisplayName = r.DisplayName;
            user.RoleId = r.RoleId;
            user.PreferredCulture = r.PreferredCulture;
            user.IsActive = r.IsActive;
            if (!string.IsNullOrWhiteSpace(r.NewPassword)) user.PasswordHash = hashing.Hash(r.NewPassword);
            if (!string.IsNullOrWhiteSpace(r.NewPin)) user.PinHash = hashing.Hash(r.NewPin);
            db.AddAudit(me, "users.update", nameof(AppUser), user.Id, user.UserName);
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        });

        var roles = api.MapGroup("/roles").WithTags("Users").RequirePermission(Permissions.UsersManage);

        roles.MapGet("/", async (IPosDbContext db, CancellationToken ct) =>
            TypedResults.Ok((await db.Roles.AsNoTracking().OrderBy(r => r.Name).ToListAsync(ct))
                .Select(r => new RoleDto(r.Id, r.Name, r.Permissions)).ToList()));

        roles.MapGet("/permissions", () => TypedResults.Ok(Permissions.All));

        roles.MapPost("/", async (SaveRoleRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            if (await db.Roles.AnyAsync(x => x.Name == r.Name, ct)) throw new DomainException(ErrorCodes.DuplicateName, r.Name);
            var role = new Role { Name = r.Name.Trim(), Permissions = r.Permissions.Intersect(Permissions.All).ToList() };
            db.Roles.Add(role);
            db.AddAudit(me, "roles.create", nameof(Role), role.Id, string.Join(",", role.Permissions));
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/roles/{role.Id}", new RoleDto(role.Id, role.Name, role.Permissions));
        });

        roles.MapPut("/{id:guid}", async (Guid id, SaveRoleRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var role = await db.Roles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new DomainException(ErrorCodes.NotFound, id);
            role.Name = r.Name.Trim();
            role.Permissions = r.Permissions.Intersect(Permissions.All).ToList();
            db.AddAudit(me, "roles.update", nameof(Role), role.Id, string.Join(",", role.Permissions));
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        });

        // ----- Store settings & business profile -----
        var settings = api.MapGroup("/settings").WithTags("Settings");

        settings.MapGet("/", async (IPosDbContext db, CancellationToken ct) => TypedResults.Ok(await db.GetSettingsAsync(ct)))
            .RequireAuthorization();

        settings.MapGet("/profiles", () => TypedResults.Ok(Enum.GetValues<BusinessProfile>()
                .ToDictionary(p => p.ToString(), Features.DefaultsFor)))
            .RequireAuthorization();

        settings.MapPut("/", async (UpdateSettingsRequest r, IPosDbContext db, ICurrentUser me, CancellationToken ct) =>
        {
            var s = await db.GetSettingsAsync(ct);
            var profileChanged = s.Profile != r.Profile;
            s.StoreName = r.StoreName;
            s.Profile = r.Profile;
            s.EnabledFeatures = r.EnabledFeatures ?? (profileChanged ? Features.DefaultsFor(r.Profile) : s.EnabledFeatures);
            s.Currency = r.Currency;
            s.DefaultCulture = r.DefaultCulture;
            s.PricesIncludeTax = r.PricesIncludeTax;
            s.DefaultTaxRate = r.DefaultTaxRate;
            s.MaxCashierDiscountPercent = r.MaxCashierDiscountPercent;
            s.AllowNegativeStock = r.AllowNegativeStock;
            s.ScaleWeightPrefix = r.ScaleWeightPrefix;
            s.ScalePricePrefix = r.ScalePricePrefix;
            s.ReceiptHeader = r.ReceiptHeader;
            s.ReceiptFooter = r.ReceiptFooter;
            if (r.EInvoicing is { } einvoicing)
            {
                if (einvoicing.IsSaudi)
                {
                    var errors = CashierPos.Zatca.ZatcaMapping.Validate(einvoicing).ToList();
                    if (!string.Equals(r.Currency, CashierPos.Zatca.ZatcaConstants.Currency, StringComparison.OrdinalIgnoreCase))
                        errors.Add("Currency must be SAR.");
                    if (!CashierPos.Zatca.ZatcaMapping.IsAllowedRate(r.DefaultTaxRate))
                        errors.Add("The default VAT rate must be 15, 5 or 0%.");
                    // ZATCA rejects invoices with other rates (BR-KSA-84), so products must be on Saudi rates before switching on.
                    var badRates = (await db.Products.Where(p => p.IsActive && p.TaxRate != 0m && p.TaxRate != 5m && p.TaxRate != 15m)
                        .OrderBy(p => p.Sku).Select(p => new { p.Sku, p.TaxRate }).Take(6).ToListAsync(ct))
                        .Select(p => $"{p.Sku} ({p.TaxRate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%)").ToList();
                    if (badRates.Count > 0)
                        errors.Add($"Active products with VAT rates ZATCA does not accept (only 15, 5 or 0%): {string.Join(", ", badRates.Take(5))}{(badRates.Count > 5 ? ", …" : "")}.");
                    if (errors.Count > 0) throw new DomainException(ErrorCodes.EInvoicingInvalid, string.Join(" ", errors));
                }
                s.EInvoicing = einvoicing;
                db.AddAudit(me, "settings.einvoicing", nameof(StoreSettings), s.Id,
                    einvoicing.IsSaudi ? $"ZATCA on, VAT {einvoicing.VatNumber}" : "e-invoicing off");
            }
            db.AddAudit(me, "settings.update", nameof(StoreSettings), s.Id, $"profile {s.Profile}");
            await db.SaveChangesAsync(ct);
            return TypedResults.Ok(s);
        }).RequirePermission(Permissions.SettingsManage);

        return api;
    }
}
