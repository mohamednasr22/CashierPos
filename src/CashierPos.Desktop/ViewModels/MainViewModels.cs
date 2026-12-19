using System.Collections.ObjectModel;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Common;

namespace CashierPos.Desktop.ViewModels;

/// <summary>Runs code on the UI thread (sync events arrive from a background thread).</summary>
public static class Ui
{
    public static SynchronizationContext? Context { get; set; }

    public static void Run(Action action)
    {
        if (Context is null || SynchronizationContext.Current == Context) action();
        else Context.Post(_ => action(), null);
    }
}

public static class ErrorText
{
    public static string Describe(Exception ex) => ex switch
    {
        DomainException d => Loc.F(d.Code, d.Args),
        ApiException a => a.Message,
        HttpRequestException or TaskCanceledException => Loc.T("Shell.Offline") + ": " + ex.Message,
        _ => ex.Message,
    };
}

public sealed class MainViewModel : ObservableObject
{
    private readonly AppServices services;
    private object? current;

    public MainViewModel(AppServices services)
    {
        this.services = services;
        if (services.Config.IsComplete) ShowLogin(); else ShowSetup();
    }

    public Loc Text => Loc.Instance;

    public object? Current { get => current; private set => Set(ref current, value); }

    public void ShowSetup() => Current = new SetupViewModel(services, this);

    public void ShowLogin() => Current = new LoginViewModel(services, this);

    public void ShowShell() => Current = new ShellViewModel(services, this);

    public static void ToggleLanguage(AppServices services)
    {
        Loc.Instance.Culture = Loc.Instance.Culture == "ar" ? "en" : "ar";
        services.Config.Culture = Loc.Instance.Culture;
        _ = services.Config.SaveAsync();
    }
}

public sealed class SetupViewModel : ObservableObject
{
    private readonly AppServices s;
    private readonly MainViewModel main;
    private string serverUrl;
    private string terminalCode;
    private string receiptPrinter;
    private string kitchenPrinter;
    private string? message;

    public SetupViewModel(AppServices services, MainViewModel main)
    {
        s = services;
        this.main = main;
        serverUrl = s.Config.ServerUrl;
        terminalCode = s.Config.TerminalCode;
        receiptPrinter = s.Config.ReceiptPrinter;
        kitchenPrinter = s.Config.KitchenPrinter;
        TestCommand = new AsyncRelayCommand(TestAsync);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        LanguageCommand = new RelayCommand(() => MainViewModel.ToggleLanguage(s));
    }

    public Loc Text => Loc.Instance;
    public string ServerUrl { get => serverUrl; set => Set(ref serverUrl, value); }
    public string TerminalCode { get => terminalCode; set => Set(ref terminalCode, value); }
    public string ReceiptPrinter { get => receiptPrinter; set => Set(ref receiptPrinter, value); }
    public string KitchenPrinter { get => kitchenPrinter; set => Set(ref kitchenPrinter, value); }
    public string? Message { get => message; private set => Set(ref message, value); }

    public AsyncRelayCommand TestCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand LanguageCommand { get; }

    private string CleanCode => new string(TerminalCode.Where(char.IsAsciiLetterOrDigit).Take(16).ToArray()).ToUpperInvariant();

    private bool Valid => CleanCode.Length > 0 && Uri.TryCreate(ServerUrl.Trim(), UriKind.Absolute, out _);

    private async Task TestAsync()
    {
        if (!Valid) { Message = Loc.T("Setup.Invalid"); return; }
        s.Api.Configure(ServerUrl, CleanCode);
        try
        {
            Message = await s.Api.PingAsync() ? Loc.T("Setup.Ok") : Loc.T("Shell.Offline");
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    private async Task SaveAsync()
    {
        if (!Valid) { Message = Loc.T("Setup.Invalid"); return; }
        s.Config.ServerUrl = ServerUrl.Trim();
        s.Config.TerminalCode = CleanCode;
        s.Config.ReceiptPrinter = ReceiptPrinter.Trim();
        s.Config.KitchenPrinter = KitchenPrinter.Trim();
        s.Config.Culture = Loc.Instance.Culture;
        await s.Config.SaveAsync();
        s.Api.Configure(s.Config.ServerUrl, s.Config.TerminalCode);
        main.ShowLogin();
    }
}

public sealed class LoginViewModel : ObservableObject
{
    private readonly AppServices s;
    private readonly MainViewModel main;
    private string userName = "";
    private string? message;
    private bool busy;

    public LoginViewModel(AppServices services, MainViewModel main)
    {
        s = services;
        this.main = main;
        SignInCommand = new AsyncRelayCommand(SignInAsync);
        SettingsCommand = new RelayCommand(main.ShowSetup);
        LanguageCommand = new RelayCommand(() => MainViewModel.ToggleLanguage(s));
    }

    public Loc Text => Loc.Instance;
    public string StoreName => s.Catalog.Settings.StoreName;
    public string TerminalCode => s.Config.TerminalCode;
    public string UserName { get => userName; set => Set(ref userName, value); }
    /// <summary>Set by the view from the PasswordBox (WPF does not bind passwords).</summary>
    public string Password { get; set; } = "";
    public string? Message { get => message; private set => Set(ref message, value); }
    public bool IsBusy { get => busy; private set => Set(ref busy, value); }

    public AsyncRelayCommand SignInCommand { get; }
    public RelayCommand SettingsCommand { get; }
    public RelayCommand LanguageCommand { get; }

    private async Task SignInAsync()
    {
        if (string.IsNullOrWhiteSpace(UserName) || Password.Length == 0) { Message = Loc.T("Login.Wrong"); return; }
        IsBusy = true;
        Message = null;
        try
        {
            var result = await s.Auth.SignInAsync(UserName, Password);
            switch (result)
            {
                case SignInResult.Online:
                case SignInResult.Offline:
                    Password = "";
                    main.ShowShell();
                    if (result == SignInResult.Offline) s.Dialogs.Info(Loc.T("Login.Offline"));
                    break;
                case SignInResult.NeedsOnlineFirst:
                    Message = Loc.T("Login.NeedOnline");
                    break;
                default:
                    Message = Loc.T("Login.Wrong");
                    break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}

public sealed class ShellViewModel : ObservableObject
{
    private readonly AppServices s;
    private readonly MainViewModel main;
    private object currentPage;
    private string syncText = "";
    private bool isOnline;

    public ShellViewModel(AppServices services, MainViewModel main)
    {
        s = services;
        this.main = main;
        Sales = new SalesViewModel(s);
        Invoices = new InvoicesViewModel(s);
        Shift = new ShiftViewModel(s);
        Products = new ProductsViewModel(s);
        Inventory = new InventoryViewModel(s);
        Zatca = new ZatcaViewModel(s);
        Audit = new AuditViewModel(s);
        currentPage = Sales;

        ShowSalesCommand = new RelayCommand(() => CurrentPage = Sales);
        ShowInvoicesCommand = new AsyncRelayCommand(async () => { CurrentPage = Invoices; await Invoices.LoadAsync(); });
        ShowShiftCommand = new AsyncRelayCommand(async () => { CurrentPage = Shift; await Shift.LoadAsync(); });
        ShowProductsCommand = new AsyncRelayCommand(async () => { CurrentPage = Products; await Products.LoadAsync(); });
        ShowInventoryCommand = new AsyncRelayCommand(async () => { CurrentPage = Inventory; await Inventory.LoadAsync(); });
        ShowZatcaCommand = new AsyncRelayCommand(async () => { CurrentPage = Zatca; await Zatca.LoadAsync(); });
        ShowAuditCommand = new AsyncRelayCommand(async () => { CurrentPage = Audit; await Audit.LoadAsync(); });
        SyncNowCommand = new AsyncRelayCommand(() => Task.Run(() => s.Sync.SyncNowAsync(pullCatalog: true)));
        LogoutCommand = new RelayCommand(Logout);
        LanguageCommand = new RelayCommand(() =>
        {
            MainViewModel.ToggleLanguage(s);
            Sales.RefreshProducts();
            UpdateSync(s.Sync.Status);
        });

        s.Sync.StatusChanged += OnSyncStatus;
        s.Catalog.Changed += OnCatalogChanged;
        UpdateSync(s.Sync.Status);
        s.Sync.Start();
    }

    public Loc Text => Loc.Instance;
    public SalesViewModel Sales { get; }
    public InvoicesViewModel Invoices { get; }
    public ShiftViewModel Shift { get; }
    public ProductsViewModel Products { get; }
    public bool CanManageProducts => s.Session.Has(Domain.Identity.Permissions.CatalogManage);
    public InventoryViewModel Inventory { get; }
    public bool CanManageInventory => s.Session.Has(Domain.Identity.Permissions.InventoryManage);
    public ZatcaViewModel Zatca { get; }
    /// <summary>Saudi e-invoicing is switched on and the user may change settings.</summary>
    public bool CanManageZatca => s.Catalog.Settings.ZatcaEnabled && s.Session.Has(Domain.Identity.Permissions.SettingsManage);
    public AuditViewModel Audit { get; }
    public bool CanViewAudit => s.Session.Has(Domain.Identity.Permissions.ReportsView) && s.Session.Has(Domain.Identity.Permissions.UsersManage);

    public object CurrentPage { get => currentPage; private set => Set(ref currentPage, value); }
    public string StoreName => s.Catalog.Settings.StoreName;
    public string UserText => $"{s.Session.DisplayName} · {s.Config.TerminalCode}";
    public string SyncText { get => syncText; private set => Set(ref syncText, value); }
    public bool IsOnline { get => isOnline; private set => Set(ref isOnline, value); }

    public RelayCommand ShowSalesCommand { get; }
    public AsyncRelayCommand ShowInvoicesCommand { get; }
    public AsyncRelayCommand ShowShiftCommand { get; }
    public AsyncRelayCommand ShowProductsCommand { get; }
    public AsyncRelayCommand ShowInventoryCommand { get; }
    public AsyncRelayCommand ShowZatcaCommand { get; }
    public AsyncRelayCommand ShowAuditCommand { get; }
    public AsyncRelayCommand SyncNowCommand { get; }
    public RelayCommand LogoutCommand { get; }
    public RelayCommand LanguageCommand { get; }

    private void OnSyncStatus(SyncStatus status) => Ui.Run(() => UpdateSync(status));

    private void OnCatalogChanged() => Ui.Run(() =>
    {
        OnPropertyChanged(nameof(StoreName));
        OnPropertyChanged(nameof(CanManageZatca));
        Sales.OnCatalogChanged();
    });

    private void UpdateSync(SyncStatus status)
    {
        IsOnline = status.Online;
        var parts = new List<string> { Loc.T(status.Online ? "Shell.Online" : "Shell.Offline") };
        if (status.Pending > 0) parts.Add(Loc.F("Shell.Pending", status.Pending));
        if (status.Failed > 0) parts.Add(Loc.F("Invoices.Failed", status.Failed));
        if (status.LastSync is { } last) parts.Add(Loc.F("Shell.LastSync", last));
        SyncText = string.Join("  ·  ", parts);
    }

    private void Logout()
    {
        s.Sync.StatusChanged -= OnSyncStatus;
        s.Catalog.Changed -= OnCatalogChanged;
        s.Sync.Stop();
        s.Auth.SignOut();
        main.ShowLogin();
    }
}

public sealed record ReportRow(string Label, string Value);

public sealed class InvoiceRow(Domain.Sales.Invoice invoice, string syncText)
{
    public Domain.Sales.Invoice Invoice { get; } = invoice;
    public string Number => Invoice.Number;
    public string Time => Invoice.IssuedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string Type => Loc.T("Sales." + (Invoice.OrderType == Domain.Enums.OrderType.Retail ? "Retail" : Invoice.OrderType.ToString()))
                          + (Invoice.TableNumber is { } t ? " " + t : Invoice.OrderNumber is { } n ? $" #{n}" : "");
    public string Cashier => Invoice.CashierName;
    public string Total => Invoice.Total.ToString("N2");
    public string Sync { get; } = syncText;
}

public sealed class InvoicesViewModel : ObservableObject
{
    private readonly AppServices s;

    public InvoicesViewModel(AppServices services)
    {
        s = services;
        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        ReprintCommand = new RelayCommand(p => { if (p is InvoiceRow row) s.Printer.Receipt(row.Invoice, s.Catalog.Settings); });
    }

    public Loc Text => Loc.Instance;
    public ObservableCollection<InvoiceRow> Rows { get; } = [];
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ReprintCommand { get; }

    public async Task LoadAsync()
    {
        var items = await s.Sales.RecentAsync();
        Rows.Clear();
        foreach (var (invoice, sync) in items)
        {
            var text = sync is null || sync.SentAt is not null ? Loc.T("Invoices.Synced")
                : sync.Failed ? Loc.F("Invoices.Failed", Loc.T(sync.LastError ?? ""))
                : Loc.T("Invoices.Waiting");
            Rows.Add(new InvoiceRow(invoice, text));
        }
    }
}

public sealed class ShiftViewModel : ObservableObject
{
    private readonly AppServices s;
    private Application.Contracts.ShiftReportDto? report;
    private string openingCash = "0";
    private string countedCash = "";

    public ShiftViewModel(AppServices services)
    {
        s = services;
        OpenCommand = new AsyncRelayCommand(OpenAsync);
        CloseCommand = new AsyncRelayCommand(CloseAsync);
        PrintXCommand = new RelayCommand(() => { if (report is not null) s.Printer.ShiftReport(report, s.Catalog.Settings, closing: false); });
    }

    public Loc Text => Loc.Instance;
    public bool HasShift => report is not null;
    public bool NoShift => report is null;
    public string OpeningCash { get => openingCash; set => Set(ref openingCash, value); }
    public string CountedCash { get => countedCash; set => Set(ref countedCash, value); }
    public ObservableCollection<ReportRow> Rows { get; } = [];

    public AsyncRelayCommand OpenCommand { get; }
    public AsyncRelayCommand CloseCommand { get; }
    public RelayCommand PrintXCommand { get; }

    public async Task LoadAsync() => Show(await s.Shifts.CurrentAsync());

    private async Task OpenAsync()
    {
        if (!TryAmount(OpeningCash, out var amount)) { s.Dialogs.Error(Loc.T("Error.InvalidAmount")); return; }
        Show(await s.Shifts.OpenAsync(amount));
    }

    private async Task CloseAsync()
    {
        if (!TryAmount(CountedCash, out var counted)) { s.Dialogs.Error(Loc.T("Error.InvalidAmount")); return; }
        if (!s.Dialogs.Confirm(Loc.F("Shift.ConfirmClose", counted))) return;
        var closed = await s.Shifts.CloseAsync(counted);
        s.Printer.ShiftReport(closed, s.Catalog.Settings, closing: true);
        CountedCash = "";
        Show(null);
        _ = Task.Run(() => s.Sync.SyncNowAsync(pullCatalog: false));
    }

    private void Show(Application.Contracts.ShiftReportDto? value)
    {
        report = value;
        Rows.Clear();
        if (value is not null)
        {
            Rows.Add(new ReportRow(Loc.T("Shift.OpenedAt"), value.OpenedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));
            Rows.Add(new ReportRow(Loc.T("Shift.OpeningCash"), value.OpeningCash.ToString("N2")));
            Rows.Add(new ReportRow(Loc.T("Shift.Invoices"), value.InvoiceCount.ToString()));
            Rows.Add(new ReportRow(Loc.T("Shift.Net"), value.NetSales.ToString("N2")));
            Rows.Add(new ReportRow(Loc.T("Sales.Discount"), value.Discounts.ToString("N2")));
            Rows.Add(new ReportRow(Loc.T("Sales.Tax"), value.Tax.ToString("N2")));
            Rows.Add(new ReportRow(Loc.T("Shift.Returns"), value.Returns.ToString("N2")));
            foreach (var (method, amount) in value.ByPaymentMethod)
                Rows.Add(new ReportRow(Loc.T("Pay." + method), amount.ToString("N2")));
            Rows.Add(new ReportRow(Loc.T("Shift.Expected"), value.ExpectedCash.ToString("N2")));
        }
        OnPropertyChanged(nameof(HasShift));
        OnPropertyChanged(nameof(NoShift));
    }

    internal static bool TryAmount(string text, out decimal amount) =>
        decimal.TryParse(text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.CurrentCulture, out amount)
        || decimal.TryParse(text.Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out amount);
}
