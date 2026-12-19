using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Identity;

namespace CashierPos.Desktop.ViewModels;

public sealed class AuditRow(AuditLogDto dto)
{
    public string Time => dto.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
    public string User => dto.UserName;
    public string Terminal => dto.TerminalCode;
    public string Action => dto.Action;
    public string Entity => dto.EntityName is null ? "" : $"{dto.EntityName} {dto.EntityId}";
    public string Details => dto.Details ?? "";
    public string Ip => dto.IpAddress ?? "";

    public AuditLogDto Dto => dto;
}

public sealed class AuditViewModel : ObservableObject
{
    private readonly AppServices s;
    private string search = "";
    private string actionFilter = "";
    private string? message;
    private DateOnly? dateFrom;
    private DateOnly? dateTo;
    private int currentPage;
    private int totalRows;
    private const int PageSize = 100;

    public AuditViewModel(AppServices services)
    {
        s = services;
        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        NextPageCommand = new AsyncRelayCommand(NextAsync, () => HasNextPage);
        PrevPageCommand = new AsyncRelayCommand(PrevAsync, () => currentPage > 0);
        ExportCsvCommand = new AsyncRelayCommand(ExportAsync);
        VerifyCommand = new AsyncRelayCommand(VerifyAsync);
    }

    public Loc Text => Loc.Instance;

    public bool CanView => s.Session.Has(Permissions.ReportsView) && s.Session.Has(Permissions.UsersManage) && s.Api.Token is not null;
    public bool CannotView => !CanView;
    public string CannotViewText => Loc.T(s.Api.Token is null ? "Audit.NeedOnline" : "Audit.NoPermission");

    public ObservableCollection<AuditRow> Rows { get; } = [];

    public string Search { get => search; set => Set(ref search, value); }
    public string ActionFilter { get => actionFilter; set => Set(ref actionFilter, value); }
    public DateTime? DateFrom
    {
        get => dateFrom?.ToDateTime(TimeOnly.MinValue);
        set
        {
            dateFrom = value is { } v ? DateOnly.FromDateTime(v) : null;
            OnPropertyChanged();
        }
    }
    public DateTime? DateTo
    {
        get => dateTo?.ToDateTime(TimeOnly.MinValue);
        set
        {
            dateTo = value is { } v ? DateOnly.FromDateTime(v) : null;
            OnPropertyChanged();
        }
    }
    public string? Message { get => message; private set => Set(ref message, value); }
    public int DisplayPage => currentPage + 1;
    public int TotalPages => Math.Max(1, (int)Math.Ceiling(totalRows / (double)PageSize));
    public string PageInfo => Loc.F("Audit.PageInfo", DisplayPage, TotalPages, totalRows);
    public bool HasNextPage => (currentPage + 1) * PageSize < totalRows;

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand NextPageCommand { get; }
    public AsyncRelayCommand PrevPageCommand { get; }
    public AsyncRelayCommand ExportCsvCommand { get; }
    public AsyncRelayCommand VerifyCommand { get; }

    public async Task LoadAsync()
    {
        OnPropertyChanged(nameof(CanView));
        OnPropertyChanged(nameof(CannotView));
        OnPropertyChanged(nameof(CannotViewText));
        if (!CanView) return;

        currentPage = 0;
        await FetchPageAsync();
    }

    private async Task FetchPageAsync()
    {
        try
        {
            var result = await s.Api.GetAuditLogsAsync(
                from: dateFrom, to: dateTo,
                action: string.IsNullOrWhiteSpace(actionFilter) ? null : actionFilter.Trim(),
                search: string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
                skip: currentPage * PageSize, take: PageSize);

            totalRows = result.Total;
            Rows.Clear();
            foreach (var dto in result.Rows) Rows.Add(new AuditRow(dto));
            Message = Loc.F("Audit.Count", totalRows);
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
        RefreshPageInfo();
    }

    private async Task NextAsync()
    {
        currentPage++;
        await FetchPageAsync();
    }

    private async Task PrevAsync()
    {
        if (currentPage > 0) currentPage--;
        await FetchPageAsync();
    }

    private void RefreshPageInfo()
    {
        OnPropertyChanged(nameof(DisplayPage));
        OnPropertyChanged(nameof(TotalPages));
        OnPropertyChanged(nameof(PageInfo));
        OnPropertyChanged(nameof(HasNextPage));
        NextPageCommand.RaiseCanExecuteChanged();
        PrevPageCommand.RaiseCanExecuteChanged();
    }

    private async Task ExportAsync()
    {
        if (!CanView) return;
        try
        {
            var all = await s.Api.GetAuditLogsAsync(
                from: dateFrom, to: dateTo,
                action: string.IsNullOrWhiteSpace(actionFilter) ? null : actionFilter.Trim(),
                search: string.IsNullOrWhiteSpace(search) ? null : search.Trim(),
                skip: 0, take: 1000);

            var sb = new StringBuilder();
            sb.AppendLine("Time,User,Terminal,Action,Entity,Details,IP");
            foreach (var r in all.Rows)
            {
                var row = new AuditRow(r);
                sb.AppendLine($"\"{row.Time}\",\"{row.User}\",\"{row.Terminal}\",\"{row.Action}\",\"{row.Entity}\",\"{Escape(row.Details)}\",\"{row.Ip}\"");
            }

            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop));
            var file = Path.Combine(dir, $"AuditLog_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            await File.WriteAllTextAsync(file, sb.ToString(), new UTF8Encoding(true));
            Message = Loc.F("Audit.Exported", file);
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    private async Task VerifyAsync()
    {
        if (!CanView) return;
        Message = "⏳ ...";
        try
        {
            var r = await s.Api.VerifyAuditChainAsync();
            Message = r.IsValid
                ? Loc.F("Audit.ChainValid", r.TotalRows)
                : Loc.F("Audit.ChainBroken", r.FirstBrokenId, r.TotalRows);
        }
        catch (Exception ex)
        {
            Message = ErrorText.Describe(ex);
        }
    }

    private static string Escape(string s) => s.Replace("\"", "\"\"");
}
