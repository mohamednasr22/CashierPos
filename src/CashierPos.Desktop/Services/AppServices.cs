using CashierPos.Desktop.Data;
using CashierPos.Desktop.Localization;
using Microsoft.EntityFrameworkCore;

namespace CashierPos.Desktop.Services;

/// <summary>Composition root: one instance of each service for the lifetime of the terminal app.</summary>
public sealed class AppServices : IDisposable
{
    public required TerminalConfig Config { get; init; }
    public required ApiClient Api { get; init; }
    public required Session Session { get; init; }
    public required CatalogCache Catalog { get; init; }
    public required AuthService Auth { get; init; }
    public required ManagerApproval Managers { get; init; }
    public required LocalSalesService Sales { get; init; }
    public required LocalShiftService Shifts { get; init; }
    public required LocalRestaurantService Restaurant { get; init; }
    public required SyncCoordinator Sync { get; init; }
    public required IDialogService Dialogs { get; init; }
    public required IPrintService Printer { get; init; }

    public static async Task<AppServices> CreateAsync(IDialogService dialogs, Func<TerminalConfig, IPrintService> printer)
    {
        await using (var db = LocalDbContext.Create())
        {
            await db.Database.EnsureCreatedAsync();
            await LocalSchemaUpgrade.ApplyAsync(db);
        }

        var config = await TerminalConfig.LoadAsync();
        Loc.Instance.Culture = config.Culture;
        Loc.Instance.Apply();

        var api = new ApiClient();
        if (config.IsComplete) api.Configure(config.ServerUrl, config.TerminalCode);

        var session = new Session();
        var catalog = new CatalogCache();
        await catalog.LoadAsync();
        var sales = new LocalSalesService(catalog, session, config);

        return new AppServices
        {
            Config = config,
            Api = api,
            Session = session,
            Catalog = catalog,
            Auth = new AuthService(api, session),
            Managers = new ManagerApproval(),
            Sales = sales,
            Shifts = new LocalShiftService(session, config),
            Restaurant = new LocalRestaurantService(catalog, session, sales),
            Sync = new SyncCoordinator(api, catalog, config),
            Dialogs = dialogs,
            Printer = printer(config),
        };
    }

    public void Dispose() => Sync.Dispose();
}
