using CashierPos.Desktop.Data;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Identity;
using CashierPos.Zatca;

namespace CashierPos.Desktop.ViewModels;

public sealed record ZatcaEnvironmentOption(ZatcaEnvironment Value, string Name);

/// <summary>
/// Registers this till with ZATCA (Fatoora) as an e-invoicing unit: the manager types the OTP from the Fatoora portal, the till
/// creates its key, passes the compliance checks and installs its production certificate. Signing starts with the next sale.
/// </summary>
public sealed class ZatcaViewModel : ObservableObject
{
    /// <summary>The developer portal accepts this fixed OTP.</summary>
    private const string SandboxOtp = "123345";

    private readonly AppServices s;
    private ZatcaEnvironmentOption environment;
    private string otp = SandboxOtp;
    private string branchName = "";
    private string status = "";
    private string? progress;
    private bool isBusy;

    public ZatcaViewModel(AppServices services)
    {
        s = services;
        Environments =
        [
            new(ZatcaEnvironment.Sandbox, Loc.T("Zatca.Env.Sandbox")),
            new(ZatcaEnvironment.Simulation, Loc.T("Zatca.Env.Simulation")),
            new(ZatcaEnvironment.Production, Loc.T("Zatca.Env.Production")),
        ];
        environment = Environments[0];
        RegisterCommand = new AsyncRelayCommand(RegisterAsync, () => !IsBusy);
    }

    public Loc Text => Loc.Instance;
    public IReadOnlyList<ZatcaEnvironmentOption> Environments { get; }

    public bool CanManage => s.Session.Has(Permissions.SettingsManage) && s.Catalog.Settings.ZatcaEnabled;
    public bool CannotManage => !CanManage;
    public string CannotManageText => Loc.T(s.Catalog.Settings.ZatcaEnabled ? "Zatca.NoPermission" : "Zatca.NotEnabled");

    public ZatcaEnvironmentOption Environment
    {
        get => environment;
        set
        {
            if (!Set(ref environment, value)) return;
            // The sandbox OTP is public; real platforms need the one the taxpayer generates in the Fatoora portal.
            Otp = value.Value == ZatcaEnvironment.Sandbox ? SandboxOtp : "";
            OnPropertyChanged(nameof(IsTestEnvironment));
        }
    }

    public bool IsTestEnvironment => environment.Value == ZatcaEnvironment.Sandbox;
    public string Otp { get => otp; set => Set(ref otp, value); }
    public string BranchName { get => branchName; set => Set(ref branchName, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public string? Progress { get => progress; private set => Set(ref progress, value); }

    public bool IsBusy
    {
        get => isBusy;
        private set { if (Set(ref isBusy, value)) RegisterCommand.RaiseCanExecuteChanged(); }
    }

    public AsyncRelayCommand RegisterCommand { get; }

    public async Task LoadAsync()
    {
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CannotManage));
        OnPropertyChanged(nameof(CannotManageText));
        if (string.IsNullOrEmpty(BranchName)) BranchName = s.Catalog.Settings.EInvoicing?.City ?? "";

        await using var db = LocalDbContext.Create();
        var registration = await ZatcaTerminal.RegistrationAsync(db);
        Status = registration is null
            ? Loc.T("Zatca.NotRegistered")
            : Loc.F("Zatca.Registered", registration.CommonName, Loc.T("Zatca.Env." + registration.Environment),
                registration.ValidUntil.ToString("yyyy-MM-dd"));
    }

    private async Task RegisterAsync()
    {
        if (!CanManage) return;
        var seller = s.Catalog.Settings.EInvoicing!;
        var errors = ZatcaMapping.Validate(seller);
        if (errors.Count > 0) { s.Dialogs.Error(Loc.T("Zatca.SellerIncomplete") + "\n" + string.Join("\n", errors)); return; }
        if (string.IsNullOrWhiteSpace(Otp)) { s.Dialogs.Error(Loc.T("Zatca.OtpRequired")); return; }

        await using (var check = LocalDbContext.Create())
        {
            if (await ZatcaTerminal.RegistrationAsync(check) is not null && !s.Dialogs.Confirm(Loc.T("Zatca.ConfirmReplace"))) return;
        }
        if (environment.Value == ZatcaEnvironment.Production && !s.Dialogs.Confirm(Loc.T("Zatca.ConfirmProduction"))) return;

        IsBusy = true;
        try
        {
            var request = new ZatcaOnboardingRequest(seller, s.Config.TerminalCode, Otp.Trim(), environment.Value, BranchName.Trim());
            var client = new ZatcaClient(ZatcaTerminal.Http, environment.Value);
            var steps = new Progress<string>(step => Progress = Loc.T("Zatca.Step." + step));
            var result = await Task.Run(() => ZatcaOnboarding.RunAsync(client, request, steps));
            using (result.Key)
            {
                await using var db = LocalDbContext.Create();
                await ZatcaTerminal.RegisterAsync(db, result);
            }
            Progress = null;
            await LoadAsync();
            try
            {
                await using var db = LocalDbContext.Create();
                var reg = await ZatcaTerminal.RegistrationAsync(db);
                if (reg is not null)
                    await s.Api.NotifyZatcaRegisteredAsync(reg.CommonName, reg.Environment.ToString(), reg.ValidUntil);
            }
            catch { /* audit is best-effort; offline is fine */ }
            s.Dialogs.Info(Loc.T("Zatca.Done"));
        }
        catch (ZatcaComplianceException ex)
        {
            Progress = null;
            s.Dialogs.Error(Loc.F("Zatca.ComplianceFailed", ex.Document) + "\n" +
                            string.Join("\n", ex.Result.Errors.Concat(ex.Result.Warnings).Select(m => "• " + m)));
        }
        catch (ZatcaApiException ex)
        {
            Progress = null;
            s.Dialogs.Error(ex.Status switch
            {
                System.Net.HttpStatusCode.TooManyRequests => Loc.T("Zatca.Busy"),
                System.Net.HttpStatusCode.BadRequest => Loc.F("Zatca.Rejected", ex.Body),
                _ => Loc.F("Zatca.ApiFailed", ex.Body),
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Progress = null;
            s.Dialogs.Error(Loc.F("Zatca.NoConnection", ex.Message));
        }
        finally
        {
            IsBusy = false;
        }
    }
}
