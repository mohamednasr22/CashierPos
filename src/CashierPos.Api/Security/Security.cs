using System.Globalization;
using System.Security.Claims;
using System.Text;
using CashierPos.Application.Abstractions;
using CashierPos.Domain.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CashierPos.Api.Security;

public static class PosClaims
{
    public const string UserId = "sub";
    public const string Name = "name";
    public const string DisplayName = "display_name";
    public const string Role = "role";
    public const string Permission = "perm";
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "CashierPos";
    public string Audience { get; set; } = "CashierPos";
    /// <summary>At least 32 characters. Keep it out of source control in production (user secrets / environment variable Jwt__Key).</summary>
    public string Key { get; set; } = "";
    public int ExpiryHours { get; set; } = 12;
}

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    public (string Token, DateTimeOffset ExpiresAt) Create(AppUser user, Role role)
    {
        var o = options.Value;
        var expires = clock.GetUtcNow().AddHours(o.ExpiryHours);

        var claims = new List<Claim>
        {
            new(PosClaims.UserId, user.Id.ToString()),
            new(PosClaims.Name, user.UserName),
            new(PosClaims.DisplayName, user.DisplayName),
            new(PosClaims.Role, role.Name),
        };
        claims.AddRange(role.Permissions.Select(p => new Claim(PosClaims.Permission, p)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.Key)), SecurityAlgorithms.HmacSha256),
        };
        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string TerminalHeader = "X-Terminal";

    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public Guid UserId => Guid.TryParse(Principal?.FindFirstValue(PosClaims.UserId), out var id) ? id : Guid.Empty;

    public string UserName => Principal?.FindFirstValue(PosClaims.Name) ?? "system";

    /// <summary>Till code from the X-Terminal header (letters and digits, max 16), default "T01".</summary>
    public string TerminalCode
    {
        get
        {
            var raw = accessor.HttpContext?.Request.Headers[TerminalHeader].ToString() ?? "";
            var clean = new string(raw.Where(char.IsAsciiLetterOrDigit).Take(16).ToArray()).ToUpperInvariant();
            return clean.Length == 0 ? "T01" : clean;
        }
    }

    public string Culture => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent
    {
        get
        {
            var ua = accessor.HttpContext?.Request.Headers.UserAgent.ToString();
            return string.IsNullOrWhiteSpace(ua) ? null : (ua.Length > 200 ? ua[..200] : ua);
        }
    }

    public bool HasPermission(string permission) => Principal?.HasClaim(PosClaims.Permission, permission) ?? false;
}

public static class PermissionPolicies
{
    /// <summary>One policy per permission, named after the permission, e.g. "sales.return".</summary>
    public static void AddPermissionPolicies(this AuthorizationOptions options)
    {
        foreach (var permission in Permissions.All)
            options.AddPolicy(permission, p => p.RequireAuthenticatedUser().RequireClaim(PosClaims.Permission, permission));
    }

    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(permission);
}
