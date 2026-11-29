using CashierPos.Api.Security;
using CashierPos.Application.Contracts;
using CashierPos.Application.Sync;
using CashierPos.Domain.Identity;

namespace CashierPos.Api.Endpoints;

/// <summary>Endpoints used by the offline-first desktop terminals.</summary>
public static class SyncEndpoints
{
    public static RouteGroupBuilder MapSyncEndpoints(this RouteGroupBuilder api)
    {
        var sync = api.MapGroup("/sync").WithTags("Sync").RequirePermission(Permissions.SalesCheckout);

        // Full catalog the terminal keeps locally: settings, categories, products + barcodes, promotions, tables, manager PINs.
        sync.MapGet("/catalog", async (SyncService service, CancellationToken ct) =>
            TypedResults.Ok(await service.CatalogAsync(ct)));

        // Shifts and invoices created on the terminal (possibly while offline). Safe to resend.
        sync.MapPost("/upload", async (SyncUploadRequest request, SyncService service, CancellationToken ct) =>
            TypedResults.Ok(await service.UploadAsync(request, ct)));

        return api;
    }
}
