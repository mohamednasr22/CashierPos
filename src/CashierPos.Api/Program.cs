using System.Text;
using System.Text.Json.Serialization;
using CashierPos.Api;
using CashierPos.Api.Endpoints;
using CashierPos.Api.Security;
using CashierPos.Application;
using CashierPos.Application.Abstractions;
using CashierPos.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Layers
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Current user + terminal
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();

// Authentication (JWT) and permission-based authorization
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection("Jwt"));
builder.Services.AddSingleton<JwtTokenService>();
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
if (jwt.Key.Length < 32)
    throw new InvalidOperationException("Jwt:Key must be at least 32 characters. Set it with user secrets or the Jwt__Key environment variable.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            NameClaimType = PosClaims.Name,
            RoleClaimType = PosClaims.Role,
        };
    });
builder.Services.AddAuthorization(o => o.AddPermissionPolicies());

// Languages: Accept-Language header, ?culture=ar query string or the .AspNetCore.Culture cookie
var cultures = builder.Configuration.GetSection("Localization:Cultures").Get<string[]>() ?? ["ar", "en"];
var defaultCulture = builder.Configuration["Localization:Default"] ?? "ar";
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
builder.Services.Configure<RequestLocalizationOptions>(o =>
{
    o.SetDefaultCulture(defaultCulture).AddSupportedCultures(cultures).AddSupportedUICultures(cultures);
    o.ApplyCurrentCultureToResponseHeaders = true;
});

// Errors as localized problem details
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseRequestLocalization();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
    app.MapOpenApi(); // /openapi/v1.json

app.MapGet("/", () => TypedResults.Ok(new { name = "CashierPos API", version = "0.1" })).ExcludeFromDescription();

var api = app.MapGroup("/api");
api.MapAdminEndpoints();
api.MapCatalogEndpoints();
api.MapInventoryEndpoints();
api.MapSalesEndpoints();
api.MapRestaurantEndpoints();
api.MapReportEndpoints();
api.MapAuditEndpoints();
api.MapSyncEndpoints();

await app.Services.InitializeDatabaseAsync(sampleData: app.Environment.IsDevelopment());

// Optional rich demo catalogue: `dotnet run -- --seed-demo` seeds ~75 products then exits.
if (args.Contains("--seed-demo"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var demoDb = scope.ServiceProvider.GetRequiredService<CashierPos.Infrastructure.Persistence.PosDbContext>();
    await CashierPos.Infrastructure.Persistence.DemoSeeder.SeedAsync(demoDb);
    return;
}

app.Run();

public partial class Program { }
