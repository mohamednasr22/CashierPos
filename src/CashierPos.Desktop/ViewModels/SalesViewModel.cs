using System.Collections.ObjectModel;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Identity;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;

namespace CashierPos.Desktop.ViewModels;

public sealed record CategoryChip(Guid? Id, string Name);

public sealed record ProductTile(Product Product, string Name, string Price);

public sealed record TableTile(Guid Id, string Number, string? Area, bool IsFree, Guid? OrderId, string Label);

public sealed record OrderTile(Guid Id, string Label, OrderType Type, RestaurantOrderStatus Status, bool IsPaid, string StatusText)
{
    public bool CanMarkReady => Status == RestaurantOrderStatus.InKitchen;
    public bool CanHandOver => Status == RestaurantOrderStatus.Ready;
}

public sealed class CartLineVm : ObservableObject
{
    private decimal quantity;
    private string? note;
    private decimal discount;

    public Guid? LineId { get; init; }
    public required Guid ProductId { get; init; }
    public required string Name { get; init; }
    public required decimal UnitPrice { get; init; }
    public bool IsWeighed { get; init; }
    public bool IsSent { get; init; }
    public string? Barcode { get; init; }

    /// <summary>A new line that exists only in the cart (not yet saved on a restaurant order) can be edited freely.</summary>
    public bool IsEditable => LineId is null && !IsSent;

    public decimal Quantity
    {
        get => quantity;
        set { if (Set(ref quantity, value)) OnPropertyChanged(nameof(LineTotal)); }
    }

    public string? Note
    {
        get => note;
        set { if (Set(ref note, value)) OnPropertyChanged(nameof(Details)); }
    }

    public decimal Discount { get => discount; set => Set(ref discount, value); }

    public decimal LineTotal => Math.Round(Quantity * UnitPrice, 2, MidpointRounding.AwayFromZero);

    public string Details => string.Join("  ", new[] { Note, IsSent ? Loc.T("Sales.SentMark") : null }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public CartItem ToItem() => new(ProductId, Quantity, UnitPrice, Note, Barcode);
}

/// <summary>
/// The till screen. Retail: scan → pay. Dine-in: pick a table → add items → send to kitchen (more rounds) → pay at the end.
/// Takeaway: add items → pay first → the order goes to the kitchen with its number → ready → handed over.
/// </summary>
public sealed class SalesViewModel : ObservableObject
{
    private readonly AppServices s;

    private string barcodeText = "";
    private string searchText = "";
    private CategoryChip? selectedCategory;
    private CartLineVm? selectedLine;
    private decimal subtotal, discountTotal, taxTotal, total;
    private decimal manualDiscountPercent;
    private string? coupon;
    private string? approvedBy;
    private OrderType mode = OrderType.Retail;
    private Guid? currentOrderId;
    private string currentOrderTitle = "";
    private bool currentOrderPaid;
    private string? customerName;
    private string? customerPhone;
    private string statusText = "";

    public SalesViewModel(AppServices services)
    {
        s = services;
        if (RestaurantEnabled) mode = OrderType.Takeaway;

        ScanCommand = new RelayCommand(Scan);
        AddProductCommand = new RelayCommand(p => { if (p is ProductTile t) Add(t.Product, null, null); });
        SelectCategoryCommand = new RelayCommand(p => SelectedCategory = p as CategoryChip);
        PlusCommand = new RelayCommand(() => ChangeQty(+1));
        MinusCommand = new RelayCommand(() => ChangeQty(-1));
        SetQtyCommand = new RelayCommand(SetQty);
        NoteCommand = new RelayCommand(SetNote);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);
        DiscountCommand = new AsyncRelayCommand(DiscountAsync);
        CouponCommand = new RelayCommand(SetCoupon);
        CustomerCommand = new RelayCommand(SetCustomer);
        ClearCommand = new RelayCommand(() => { if (!HasUnsavedLines || s.Dialogs.Confirm(Loc.T("Sales.Clear") + "?")) Reset(); });
        PayCommand = new AsyncRelayCommand(PayAsync);
        SendToKitchenCommand = new AsyncRelayCommand(SendToKitchenAsync);
        ModeCommand = new AsyncRelayCommand(p => SetModeAsync(p as string));
        SelectTableCommand = new AsyncRelayCommand(p => p is TableTile t ? SelectTableAsync(t) : Task.CompletedTask);
        OpenOrderCommand = new AsyncRelayCommand(p => p is OrderTile o ? LoadOrderAsync(o.Id, keepDiscount: false) : Task.CompletedTask);
        MarkReadyCommand = new AsyncRelayCommand(p => p is OrderTile o ? RunAndRefresh(() => s.Restaurant.MarkReadyAsync(o.Id)) : Task.CompletedTask);
        HandOverCommand = new AsyncRelayCommand(p => p is OrderTile o ? RunAndRefresh(() => s.Restaurant.MarkServedAsync(o.Id)) : Task.CompletedTask);
        CancelOrderCommand = new AsyncRelayCommand(CancelOrderAsync);
        RefreshOrdersCommand = new AsyncRelayCommand(RefreshRestaurantAsync);

        OnCatalogChanged();
    }

    public Loc Text => Loc.Instance;

    // ----- catalog -----
    public ObservableCollection<CategoryChip> Categories { get; } = [];
    public ObservableCollection<ProductTile> Products { get; } = [];

    public string BarcodeText { get => barcodeText; set => Set(ref barcodeText, value); }

    public string SearchText
    {
        get => searchText;
        set { if (Set(ref searchText, value)) RefreshProducts(); }
    }

    public CategoryChip? SelectedCategory
    {
        get => selectedCategory;
        set { if (Set(ref selectedCategory, value)) RefreshProducts(); }
    }

    // ----- cart -----
    public ObservableCollection<CartLineVm> Lines { get; } = [];
    public CartLineVm? SelectedLine { get => selectedLine; set => Set(ref selectedLine, value); }
    public decimal Subtotal { get => subtotal; private set => Set(ref subtotal, value); }
    public decimal DiscountTotal { get => discountTotal; private set => Set(ref discountTotal, value); }
    public decimal TaxTotal { get => taxTotal; private set => Set(ref taxTotal, value); }
    public decimal Total { get => total; private set => Set(ref total, value); }
    public string Currency => s.Catalog.Settings.Currency;
    public string StatusText { get => statusText; private set => Set(ref statusText, value); }

    public string DiscountInfo =>
        string.Join("  ", new[]
        {
            manualDiscountPercent > 0 ? $"{Loc.T("Sales.Discount")} {manualDiscountPercent:0.##}%" + (approvedBy is null ? "" : $" ({approvedBy})") : null,
            coupon is null ? null : $"{Loc.T("Sales.Coupon").TrimEnd('…')} {coupon}",
            customerName is null ? null : $"{customerName} {customerPhone}".Trim(),
        }.Where(x => x is not null));

    // ----- restaurant -----
    public bool RestaurantEnabled => s.Catalog.RestaurantEnabled;
    public ObservableCollection<TableTile> Tables { get; } = [];
    public ObservableCollection<OrderTile> OpenOrders { get; } = [];

    public OrderType Mode
    {
        get => mode;
        private set
        {
            if (!Set(ref mode, value)) return;
            OnPropertyChanged(nameof(IsRetail));
            OnPropertyChanged(nameof(IsDineIn));
            OnPropertyChanged(nameof(IsTakeaway));
            OnPropertyChanged(nameof(PayText));
        }
    }

    public bool IsRetail => Mode == OrderType.Retail;
    public bool IsDineIn => Mode == OrderType.DineIn;
    public bool IsTakeaway => Mode == OrderType.Takeaway;
    public string PayText => Loc.T(IsTakeaway && !currentOrderPaid ? "Sales.PayAndSend" : "Sales.Pay");
    public string CurrentOrderTitle { get => currentOrderTitle; private set => Set(ref currentOrderTitle, value); }
    public bool HasCurrentOrder => currentOrderId is not null;
    private bool HasUnsavedLines => Lines.Any(l => l.LineId is null);

    // ----- commands -----
    public RelayCommand ScanCommand { get; }
    public RelayCommand AddProductCommand { get; }
    public RelayCommand SelectCategoryCommand { get; }
    public RelayCommand PlusCommand { get; }
    public RelayCommand MinusCommand { get; }
    public RelayCommand SetQtyCommand { get; }
    public RelayCommand NoteCommand { get; }
    public AsyncRelayCommand RemoveCommand { get; }
    public AsyncRelayCommand DiscountCommand { get; }
    public RelayCommand CouponCommand { get; }
    public RelayCommand CustomerCommand { get; }
    public RelayCommand ClearCommand { get; }
    public AsyncRelayCommand PayCommand { get; }
    public AsyncRelayCommand SendToKitchenCommand { get; }
    public AsyncRelayCommand ModeCommand { get; }
    public AsyncRelayCommand SelectTableCommand { get; }
    public AsyncRelayCommand OpenOrderCommand { get; }
    public AsyncRelayCommand MarkReadyCommand { get; }
    public AsyncRelayCommand HandOverCommand { get; }
    public AsyncRelayCommand CancelOrderCommand { get; }
    public AsyncRelayCommand RefreshOrdersCommand { get; }

    /// <summary>Raised after every action so the view puts the cursor back in the barcode box.</summary>
    public event Action? FocusBarcode;

    public void OnCatalogChanged()
    {
        var keep = SelectedCategory?.Id;
        Categories.Clear();
        Categories.Add(new CategoryChip(null, Loc.T("Sales.All")));
        foreach (var c in s.Catalog.Categories) Categories.Add(new CategoryChip(c.Id, c.DisplayName(Loc.Instance.Culture)));
        selectedCategory = Categories.FirstOrDefault(c => c.Id == keep) ?? Categories[0];
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(RestaurantEnabled));
        OnPropertyChanged(nameof(Currency));
        RefreshProducts();
        Recalculate();
        if (RestaurantEnabled) _ = RefreshRestaurantSafeAsync();
    }

    public void RefreshProducts()
    {
        Products.Clear();
        var culture = Loc.Instance.Culture;
        foreach (var p in s.Catalog.Search(SearchText, SelectedCategory?.Id).Take(150))
            Products.Add(new ProductTile(p, p.DisplayName(culture), p.Price.ToString("N2")));
        OnPropertyChanged(nameof(PayText));
        OnPropertyChanged(nameof(DiscountInfo));
    }

    // ===== cart editing =====

    private void Scan()
    {
        var code = BarcodeText.Trim();
        BarcodeText = "";
        if (code.Length == 0) return;

        var found = s.Catalog.FindByBarcode(code);
        if (found is { } hit)
        {
            Add(hit.Product, hit.Quantity, code);
            return;
        }

        var bySku = s.Catalog.Products.FirstOrDefault(p => string.Equals(p.Sku, code, StringComparison.OrdinalIgnoreCase));
        if (bySku is not null) Add(bySku, null, null);
        else Status(Loc.F("Sales.NotFound", code));
    }

    private void Add(Product product, decimal? quantity, string? barcode)
    {
        if (currentOrderPaid) { s.Dialogs.Error(Loc.T("Error.OrderAlreadyPaid")); return; }

        var qty = quantity;
        if (qty is null && product.IsWeighed)
        {
            var input = s.Dialogs.Prompt(product.DisplayName(Loc.Instance.Culture), Loc.T("Sales.EnterWeight"));
            if (input is null) return;
            if (!ShiftViewModel.TryAmount(input, out var weight) || weight <= 0) { s.Dialogs.Error(Loc.T("Error.InvalidQuantity")); return; }
            qty = weight;
        }

        var existing = product.IsWeighed ? null
            : Lines.FirstOrDefault(l => l.IsEditable && l.ProductId == product.Id && string.IsNullOrEmpty(l.Note));
        if (existing is not null)
        {
            existing.Quantity += qty ?? 1;
            SelectedLine = existing;
        }
        else
        {
            var line = new CartLineVm
            {
                ProductId = product.Id,
                Name = product.DisplayName(Loc.Instance.Culture),
                UnitPrice = product.Price,
                IsWeighed = product.IsWeighed,
                Barcode = barcode,
                Quantity = qty ?? 1,
            };
            Lines.Add(line);
            SelectedLine = line;
        }
        Recalculate();
        Status("");
    }

    private void ChangeQty(int delta)
    {
        if (SelectedLine is not { IsEditable: true } line) return;
        var next = line.Quantity + delta;
        if (next <= 0) Lines.Remove(line);
        else line.Quantity = next;
        Recalculate();
    }

    private void SetQty()
    {
        if (SelectedLine is not { IsEditable: true } line) return;
        var input = s.Dialogs.Prompt(line.Name, Loc.T(line.IsWeighed ? "Sales.EnterWeight" : "Sales.EnterQty"), line.Quantity.ToString("0.###"));
        if (input is null) return;
        if (!ShiftViewModel.TryAmount(input, out var qty) || qty <= 0) { s.Dialogs.Error(Loc.T("Error.InvalidQuantity")); return; }
        line.Quantity = qty;
        Recalculate();
    }

    private void SetNote()
    {
        if (SelectedLine is not { IsEditable: true } line) return;
        var input = s.Dialogs.Prompt(line.Name, Loc.T("Sales.EnterNote"), line.Note ?? "");
        if (input is null) return;
        line.Note = string.IsNullOrWhiteSpace(input) ? null : input.Trim();
        Recalculate();
    }

    private async Task RemoveAsync()
    {
        if (SelectedLine is not { } line) return;
        if (line.IsSent) { s.Dialogs.Error(Loc.T("Error.InvalidOrderState")); return; }
        if (line.LineId is { } lineId && currentOrderId is { } orderId)
        {
            await s.Restaurant.RemoveLineAsync(orderId, lineId);
            await LoadOrderAsync(orderId, keepDiscount: true);
            return;
        }
        Lines.Remove(line);
        Recalculate();
    }

    private async Task DiscountAsync()
    {
        var input = s.Dialogs.Prompt(Loc.T("Sales.DiscountBtn"), Loc.T("Sales.EnterDiscount"), manualDiscountPercent.ToString("0.##"));
        if (input is null) return;
        if (!ShiftViewModel.TryAmount(input, out var percent) || percent is < 0 or > 100) { s.Dialogs.Error(Loc.T("Error.InvalidDiscount")); return; }

        string? approver = null;
        if (percent > s.Catalog.Settings.MaxCashierDiscountPercent && !s.Session.Has(Permissions.DiscountOverride))
        {
            var pin = s.Dialogs.Prompt(Loc.T("Sales.DiscountBtn"), Loc.T("Sales.ManagerPin"), password: true);
            if (pin is null) return;
            approver = await s.Managers.VerifyAsync(pin);
            if (approver is null) { s.Dialogs.Error(Loc.T("Sales.WrongPin")); return; }
        }

        manualDiscountPercent = percent;
        approvedBy = approver;
        Recalculate();
    }

    private void SetCoupon()
    {
        var input = s.Dialogs.Prompt(Loc.T("Sales.Coupon"), Loc.T("Sales.EnterCoupon"), coupon ?? "");
        if (input is null) return;
        coupon = string.IsNullOrWhiteSpace(input) ? null : input.Trim();
        Recalculate();
    }

    private void SetCustomer()
    {
        var name = s.Dialogs.Prompt(Loc.T("Sales.Customer"), Loc.T("Sales.EnterCustomer"), customerName ?? "");
        if (name is null) return;
        var parts = name.Split(['-', '،', ','], 2, StringSplitOptions.TrimEntries);
        customerName = parts[0].Length == 0 ? null : parts[0];
        customerPhone = parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null;
        OnPropertyChanged(nameof(DiscountInfo));
    }

    private void Recalculate()
    {
        var items = Lines.Select(l => l.ToItem()).ToList();
        if (items.Count == 0)
        {
            Subtotal = DiscountTotal = TaxTotal = Total = 0;
        }
        else
        {
            var preview = s.Sales.Preview(items, manualDiscountPercent, coupon);
            for (var i = 0; i < Lines.Count; i++) Lines[i].Discount = preview.Totals.Lines[i].Discount;
            Subtotal = preview.Totals.Subtotal;
            DiscountTotal = preview.Totals.DiscountTotal;
            TaxTotal = preview.Totals.TaxTotal;
            Total = preview.Totals.Total;
        }
        OnPropertyChanged(nameof(DiscountInfo));
        OnPropertyChanged(nameof(HasCurrentOrder));
        OnPropertyChanged(nameof(PayText));
        FocusBarcode?.Invoke();
    }

    private void Reset()
    {
        Lines.Clear();
        SelectedLine = null;
        manualDiscountPercent = 0;
        coupon = null;
        approvedBy = null;
        customerName = null;
        customerPhone = null;
        currentOrderId = null;
        currentOrderPaid = false;
        CurrentOrderTitle = "";
        Recalculate();
    }

    // ===== payment =====

    private async Task PayAsync()
    {
        if (Lines.Count == 0) { s.Dialogs.Error(Loc.T("Sales.Empty")); return; }

        switch (Mode)
        {
            case OrderType.Retail:
            {
                var payments = s.Dialogs.Payment(Total);
                if (payments is null) return;
                var invoice = await s.Sales.CheckoutAsync(Lines.Select(l => l.ToItem()).ToList(), payments, manualDiscountPercent, coupon,
                    approvedBy, new OrderContext(OrderType.Retail, CustomerName: customerName, CustomerPhone: customerPhone));
                Finish(invoice);
                break;
            }
            case OrderType.DineIn:
            {
                if (currentOrderId is not { } orderId) { s.Dialogs.Error(Loc.T("Sales.ChooseTable")); return; }
                await SaveNewLinesAsync(orderId);
                var order = await s.Restaurant.GetAsync(orderId);
                if (order.Lines.Any(l => !l.SentToKitchen)) PrintTicket(await s.Restaurant.SendToKitchenAsync(orderId));
                await LoadOrderAsync(orderId, keepDiscount: true);

                var payments = s.Dialogs.Payment(Total);
                if (payments is null) return;
                var invoice = await s.Restaurant.PayAsync(orderId, payments, manualDiscountPercent, coupon, approvedBy);
                Finish(invoice);
                break;
            }
            case OrderType.Takeaway:
            {
                Guid orderId;
                if (currentOrderId is { } existing)
                {
                    orderId = existing;
                    await SaveNewLinesAsync(orderId);
                }
                else
                {
                    var created = await s.Restaurant.CreateAsync(OrderType.Takeaway, null, customerName, customerPhone, Lines.Select(l => l.ToItem()).ToList());
                    orderId = created.Id;
                    currentOrderId = orderId;
                }

                Invoice? invoice = null;
                if (!currentOrderPaid)
                {
                    await LoadOrderAsync(orderId, keepDiscount: true);
                    var payments = s.Dialogs.Payment(Total);
                    if (payments is null) { await RefreshRestaurantAsync(); return; }
                    invoice = await s.Restaurant.PayAsync(orderId, payments, manualDiscountPercent, coupon, approvedBy);
                    s.Printer.Receipt(invoice, s.Catalog.Settings);
                }

                var order = await s.Restaurant.GetAsync(orderId);
                if (order.Lines.Any(l => !l.SentToKitchen)) PrintTicket(await s.Restaurant.SendToKitchenAsync(orderId));

                Status(invoice is null ? Loc.F("Sales.Sent", RestaurantKitchenLabel(order)) : Loc.F("Sales.Done", invoice.Number) + " · " + RestaurantKitchenLabel(order));
                Reset();
                await RefreshRestaurantAsync();
                break;
            }
        }
    }

    private void Finish(Invoice invoice)
    {
        s.Printer.Receipt(invoice, s.Catalog.Settings);
        Reset();
        Status(Loc.F("Sales.Done", invoice.Number));
        if (RestaurantEnabled) _ = RefreshRestaurantSafeAsync();
        _ = Task.Run(() => s.Sync.SyncNowAsync(pullCatalog: false));
    }

    // ===== restaurant =====

    private async Task SendToKitchenAsync()
    {
        if (Mode == OrderType.Takeaway && !currentOrderPaid) { s.Dialogs.Error(Loc.T("Error.TakeawayMustBePaidFirst")); return; }
        if (currentOrderId is not { } orderId) { s.Dialogs.Error(Loc.T("Sales.ChooseTable")); return; }

        await SaveNewLinesAsync(orderId);
        var ticket = await s.Restaurant.SendToKitchenAsync(orderId);
        PrintTicket(ticket);
        await LoadOrderAsync(orderId, keepDiscount: true);
        Status(Loc.F("Sales.Sent", ticket.Label));
        await RefreshRestaurantAsync();
    }

    private async Task SelectTableAsync(TableTile table)
    {
        if (table.OrderId is { } existing)
        {
            if (HasUnsavedLines && currentOrderId != existing && !s.Dialogs.Confirm(Loc.T("Sales.Clear") + "?")) return;
            await LoadOrderAsync(existing, keepDiscount: false);
            return;
        }

        if (currentOrderId is { } orderId && !currentOrderPaid)
        {
            // Move the current order (dine-in → another table, or takeaway → dine-in) to this free table.
            await SaveNewLinesAsync(orderId);
            await s.Restaurant.SwitchTypeAsync(orderId, OrderType.DineIn, table.Id);
            await LoadOrderAsync(orderId, keepDiscount: true);
        }
        else
        {
            var newLines = Lines.Where(l => l.LineId is null).Select(l => l.ToItem()).ToList();
            var order = await s.Restaurant.CreateAsync(OrderType.DineIn, table.Id, customerName, customerPhone, newLines);
            await LoadOrderAsync(order.Id, keepDiscount: true);
        }
        await RefreshRestaurantAsync();
    }

    private async Task SetModeAsync(string? value)
    {
        if (!Enum.TryParse<OrderType>(value, out var next) || next == Mode) return;

        if (currentOrderId is { } orderId && !currentOrderPaid && next != OrderType.Retail)
        {
            Guid? tableId = null;
            if (next == OrderType.DineIn)
            {
                var number = s.Dialogs.Prompt(Loc.T("Sales.DineIn"), Loc.T("Sales.EnterTable"));
                if (number is null) return;
                var table = Tables.FirstOrDefault(t => t.Number == number.Trim());
                if (table is null) { s.Dialogs.Error(Loc.T("Error.TableRequired")); return; }
                if (!table.IsFree && table.OrderId != orderId) { s.Dialogs.Error(Loc.F("Sales.TableBusy", table.Number)); return; }
                tableId = table.Id;
            }
            await SaveNewLinesAsync(orderId);
            await s.Restaurant.SwitchTypeAsync(orderId, next, tableId);
            await LoadOrderAsync(orderId, keepDiscount: true);
            await RefreshRestaurantAsync();
            return;
        }

        if (currentOrderId is not null)
        {
            // Leave the open order where it is and start a fresh cart in the new mode.
            if (HasUnsavedLines && !s.Dialogs.Confirm(Loc.T("Sales.Clear") + "?")) return;
            Reset();
        }
        Mode = next;
        Recalculate();
    }

    private async Task CancelOrderAsync()
    {
        if (currentOrderId is not { } orderId) { Reset(); return; }
        if (!s.Dialogs.Confirm(Loc.T("Sales.ConfirmCancel"))) return;
        await s.Restaurant.CancelAsync(orderId);
        Reset();
        await RefreshRestaurantAsync();
    }

    private async Task LoadOrderAsync(Guid orderId, bool keepDiscount)
    {
        var order = await s.Restaurant.GetAsync(orderId);
        if (!keepDiscount)
        {
            manualDiscountPercent = 0;
            coupon = null;
            approvedBy = null;
        }

        currentOrderId = order.Id;
        currentOrderPaid = order.IsPaid;
        customerName = order.CustomerName;
        customerPhone = order.CustomerPhone;
        Mode = order.Type;
        CurrentOrderTitle = RestaurantKitchenLabel(order) + (order.IsPaid ? " ✓" : "");

        Lines.Clear();
        foreach (var l in order.Lines.OrderBy(l => l.Round).ThenBy(l => l.CreatedAt))
        {
            Lines.Add(new CartLineVm
            {
                LineId = l.Id,
                ProductId = l.ProductId,
                Name = l.ProductName,
                UnitPrice = l.UnitPrice,
                IsSent = l.SentToKitchen,
                Quantity = l.Quantity,
                Note = l.Modifiers,
            });
        }
        Recalculate();
    }

    private async Task SaveNewLinesAsync(Guid orderId)
    {
        var newLines = Lines.Where(l => l.LineId is null).Select(l => l.ToItem()).ToList();
        if (newLines.Count > 0) await s.Restaurant.AddItemsAsync(orderId, newLines);
    }

    private async Task RunAndRefresh(Func<Task> action)
    {
        await action();
        await RefreshRestaurantAsync();
    }

    private async Task RefreshRestaurantSafeAsync()
    {
        try { await RefreshRestaurantAsync(); }
        catch (Exception ex) { Status(ErrorText.Describe(ex)); }
    }

    private async Task RefreshRestaurantAsync()
    {
        if (!RestaurantEnabled) return;
        var tables = await s.Restaurant.TablesAsync();
        var orders = await s.Restaurant.OpenOrdersAsync();

        Tables.Clear();
        foreach (var t in tables)
        {
            var order = orders.FirstOrDefault(o => o.Type == OrderType.DineIn && o.TableId == t.Id);
            var label = order is null ? t.Number : $"{t.Number}\n{order.Lines.Sum(l => l.Quantity * l.UnitPrice):N0}";
            Tables.Add(new TableTile(t.Id, t.Number, t.Area, order is null && t.Status == TableStatus.Free, order?.Id, label));
        }

        OpenOrders.Clear();
        foreach (var o in orders)
            OpenOrders.Add(new OrderTile(o.Id, RestaurantKitchenLabel(o), o.Type, o.Status, o.IsPaid, StatusName(o)));
    }

    private static string StatusName(RestaurantOrder o) => o.Status switch
    {
        RestaurantOrderStatus.InKitchen => Loc.T("Receipt.Kitchen"),
        RestaurantOrderStatus.Ready => Loc.T("Sales.Ready"),
        RestaurantOrderStatus.Served => Loc.T("Sales.Served"),
        _ => o.IsPaid ? "✓" : "",
    };

    private string RestaurantKitchenLabel(RestaurantOrder order) =>
        LocalRestaurantService.KitchenLabel(order) + (string.IsNullOrWhiteSpace(order.CustomerName) ? "" : " · " + order.CustomerName);

    private void PrintTicket(Application.Contracts.KitchenTicketDto ticket) => s.Printer.KitchenTicket(ticket, s.Catalog.Settings);

    private void Status(string text)
    {
        StatusText = text;
        FocusBarcode?.Invoke();
    }
}
