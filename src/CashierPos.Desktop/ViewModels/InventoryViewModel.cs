using System.Collections.ObjectModel;
using CashierPos.Application.Contracts;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Identity;

namespace CashierPos.Desktop.ViewModels;

public sealed class StockRow(StockLevelDto s)
{
    public StockLevelDto Dto { get; } = s;
    public Guid ProductId => Dto.ProductId;
    public string ProductName => Dto.ProductName;
    public string Sku => Dto.Sku;
    public string Warehouse => Dto.WarehouseName;
    public string Quantity => Dto.Quantity.ToString("N2");
    public string ReorderLevel => Dto.ReorderLevel.ToString("0.##");
    public bool IsLow => Dto.IsLow;
    public string Display => $"{ProductName} ({Sku})";
}

public sealed record ProductOption(Guid Id, string Name, string Sku)
{
    public string Display => $"{Name} ({Sku})";
}

/// <summary>
/// Stock control: see what's on hand, receive new goods (which adds to stock and sets weighted-average cost),
/// and record stock adjustments (gains or losses, with a reason). Sales already deduct from stock on the server
/// as soon as the invoice is accepted, so the till just needs to keep receipts up to date.
/// </summary>
public sealed class InventoryViewModel : ObservableObject
{
    private readonly AppServices s;
    private string search = "";
    private bool lowOnly;
    private string? message;

    // Receive form
    private ProductOption? receiveProduct;
    private string receiveQty = "";
    private string receiveCost = "";
    private WarehouseItem? receiveWarehouse;
    private string receiveBatch = "";
    private string receiveReference = "";

    // Adjust form
    private ProductOption? adjustProduct;
    private string adjustQty = "";
    private string adjustReason = "";
    private WarehouseItem? adjustWarehouse;

    public InventoryViewModel(AppServices services)
    {
        s = services;
        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        ReceiveCommand = new AsyncRelayCommand(ReceiveAsync);
        AdjustCommand = new AsyncRelayCommand(AdjustAsync);
    }

    public Loc Text => Loc.Instance;

    public bool CanManage => s.Session.Has(Permissions.InventoryManage) && s.Api.Token is not null;
    public bool CannotManage => !CanManage;
    public string CannotManageText => Loc.T(s.Session.Has(Permissions.InventoryManage) ? "Inventory.NeedOnline" : "Inventory.NoPermission");

    public ObservableCollection<StockRow> Rows { get; } = [];
    public ObservableCollection<ProductOption> Products { get; } = [];
    public ObservableCollection<WarehouseItem> Warehouses { get; } = [];

    public string Search { get => search; set => Set(ref search, value); }
    public bool LowOnly { get => lowOnly; set { if (Set(ref lowOnly, value)) _ = LoadAsync(); } }
    public string? Message { get => message; private set => Set(ref message, value); }

    public ProductOption? ReceiveProduct { get => receiveProduct; set => Set(ref receiveProduct, value); }
    public string ReceiveQty { get => receiveQty; set => Set(ref receiveQty, value); }
    public string ReceiveCost { get => receiveCost; set => Set(ref receiveCost, value); }
    public WarehouseItem? ReceiveWarehouse { get => receiveWarehouse; set => Set(ref receiveWarehouse, value); }
    public string ReceiveBatch { get => receiveBatch; set => Set(ref receiveBatch, value); }
    public string ReceiveReference { get => receiveReference; set => Set(ref receiveReference, value); }

    public ProductOption? AdjustProduct { get => adjustProduct; set => Set(ref adjustProduct, value); }
    public string AdjustQty { get => adjustQty; set => Set(ref adjustQty, value); }
    public string AdjustReason { get => adjustReason; set => Set(ref adjustReason, value); }
    public WarehouseItem? AdjustWarehouse { get => adjustWarehouse; set => Set(ref adjustWarehouse, value); }

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand ReceiveCommand { get; }
    public AsyncRelayCommand AdjustCommand { get; }

    public async Task LoadAsync()
    {
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CannotManage));
        OnPropertyChanged(nameof(CannotManageText));
        if (!CanManage) return;

        await LoadWarehousesAsync();
        await LoadProductsAsync();
        await LoadLevelsAsync();
    }

    private async Task LoadWarehousesAsync()
    {
        var list = await s.Api.GetWarehousesAsync();
        var keepReceive = receiveWarehouse?.Id;
        var keepAdjust = adjustWarehouse?.Id;
        Warehouses.Clear();
        foreach (var w in list) Warehouses.Add(w);
        ReceiveWarehouse = Warehouses.FirstOrDefault(w => w.Id == keepReceive) ?? Warehouses.FirstOrDefault(w => w.IsDefault) ?? Warehouses.FirstOrDefault();
        AdjustWarehouse = Warehouses.FirstOrDefault(w => w.Id == keepAdjust) ?? ReceiveWarehouse;
    }

    private async Task LoadProductsAsync()
    {
        var list = await s.Api.GetProductsAsync(search: null);
        var keepReceive = receiveProduct?.Id;
        var keepAdjust = adjustProduct?.Id;
        Products.Clear();
        foreach (var p in list.Where(p => p.IsActive && p.TrackStock).OrderBy(p => p.DisplayName))
            Products.Add(new ProductOption(p.Id, p.DisplayName, p.Sku));
        ReceiveProduct = Products.FirstOrDefault(p => p.Id == keepReceive);
        AdjustProduct = Products.FirstOrDefault(p => p.Id == keepAdjust);
    }

    private async Task LoadLevelsAsync()
    {
        var list = await s.Api.GetStockLevelsAsync(LowOnly, Search);
        Rows.Clear();
        foreach (var it in list.OrderBy(i => i.ProductName)) Rows.Add(new StockRow(it));
        Message = Loc.F("Inventory.Count", Rows.Count);
    }

    private async Task ReceiveAsync()
    {
        if (ReceiveProduct is null) { s.Dialogs.Error(Loc.T("Inventory.PickProduct")); return; }
        if (!ShiftViewModel.TryAmount(ReceiveQty, out var qty) || qty <= 0) { s.Dialogs.Error(Loc.T("Inventory.InvalidQty")); return; }
        decimal cost = 0;
        if (ReceiveCost.Trim().Length > 0 && (!ShiftViewModel.TryAmount(ReceiveCost, out cost) || cost < 0))
        { s.Dialogs.Error(Loc.T("Inventory.InvalidCost")); return; }

        var body = new GoodsReceiptRequest(
            ReceiveProduct.Id, qty, cost, ReceiveWarehouse?.Id,
            BatchNo: string.IsNullOrWhiteSpace(ReceiveBatch) ? null : ReceiveBatch.Trim(),
            ExpiryDate: null,
            Reference: string.IsNullOrWhiteSpace(ReceiveReference) ? null : ReceiveReference.Trim());

        await s.Api.ReceiveStockAsync(body);
        Message = Loc.F("Inventory.Received", qty.ToString("0.##"), ReceiveProduct.Name);
        ReceiveQty = "";
        ReceiveCost = "";
        ReceiveBatch = "";
        ReceiveReference = "";
        await LoadLevelsAsync();
    }

    private async Task AdjustAsync()
    {
        if (AdjustProduct is null) { s.Dialogs.Error(Loc.T("Inventory.PickProduct")); return; }
        if (!ShiftViewModel.TryAmount(AdjustQty, out var qty) || qty == 0) { s.Dialogs.Error(Loc.T("Inventory.InvalidQty")); return; }
        var reason = AdjustReason.Trim();
        if (reason.Length == 0) { s.Dialogs.Error(Loc.T("Inventory.ReasonRequired")); return; }

        var body = new StockAdjustmentRequest(AdjustProduct.Id, qty, reason, AdjustWarehouse?.Id);
        await s.Api.AdjustStockAsync(body);
        Message = Loc.F("Inventory.Adjusted", qty.ToString("+0.##;-0.##;0"), AdjustProduct.Name);
        AdjustQty = "";
        AdjustReason = "";
        await LoadLevelsAsync();
    }
}
