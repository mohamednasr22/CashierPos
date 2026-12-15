using CashierPos.Application.Abstractions;
using CashierPos.Infrastructure.Persistence;
using CashierPos.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CashierPos.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Pos")
                               ?? throw new InvalidOperationException("Connection string 'Pos' is missing.");

        services.AddDbContext<PosDbContext>(o => o.UseSqlServer(connectionString));
        services.AddScoped<IPosDbContext>(sp => sp.GetRequiredService<PosDbContext>());
        services.AddScoped<IInvoiceNumberGenerator, InvoiceNumberGenerator>();
        services.AddSingleton<IPasswordHashing, PasswordHashing>();
        return services;
    }

    /// <summary>
    /// Applies migrations (or creates the schema when no migration has been added yet) and seeds defaults.
    /// </summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, bool sampleData)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PosDbContext>();

        if (db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync();
        else
        {
            await db.Database.EnsureCreatedAsync();
            await SchemaUpgrade.ApplyAsync(db);
        }

        await DbSeeder.SeedAsync(db, scope.ServiceProvider.GetRequiredService<IPasswordHashing>(), sampleData);
    }
}
