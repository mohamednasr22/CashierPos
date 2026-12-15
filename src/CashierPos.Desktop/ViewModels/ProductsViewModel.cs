using System.Collections.ObjectModel;
using CashierPos.Application.Contracts;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Mvvm;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Common;
using CashierPos.Domain.Identity;

namespace CashierPos.Desktop.ViewModels;

public sealed record CategoryOption(Guid? Id, string Name);

public sealed class ProductRow(ProductDto product, string category)
{
    public ProductDto Product { get; } = product;
    public string Name => Product.DisplayName;
    public string Sku => Product.Sku;
    public string Category { get; } = category;
    public string Price => Product.Price.ToString("N2");
    public string Barcodes => string.Join(", ", Product.Barcodes);
    public string Status => Loc.T(Product.IsActive ? "Products.Active" : "Products.Inactive");
}

/// <summary>
/// Add and edit products and categories on the server. Needs a connection and the catalog.manage permission;
/// after each save the till pulls the catalog so the product can be sold here straight away.
/// </summary>
public sealed class ProductsViewModel : ObservableObject
{
    private static readonly string[] DefaultUnits = ["pcs", "kg", "g", "l", "box", "pack"];

    private readonly AppServices s;
    private ProductDto? editing;
    private ProductRow? selected;
    private string search = "";
    private string? message;

    private string nameAr = "";
    private string nameEn = "";
    private string sku = "";
    private Guid? categoryId;
    private string unit = "pcs";
    private string price = "";
    private string cost = "";
    private string reorderLevel = "0";
    private bool trackStock = true;
    private bool isActive = true;
    private bool isWeighed;
    private string barcodes = "";
    private string newBarcode = "";

    public ProductsViewModel(AppServices services)
    {
        s = services;
        SearchCommand = new AsyncRelayCommand(LoadAsync);
        NewCommand = new RelayCommand(StartNew);
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        GenerateBarcodeCommand = new AsyncRelayCommand(GenerateBarcodeAsync, () => editing is not null);
        AddCategoryCommand = new AsyncRelayCommand(AddCategoryAsync);
    }

    public Loc Text => Loc.Instance;

    /// <summary>Signed in online (has a token) with permission to manage the catalog.</summary>
    public bool CanManage => s.Session.Has(Permissions.CatalogManage) && s.Api.Token is not null;
    public bool CannotManage => !CanManage;
    public string CannotManageText => Loc.T(s.Session.Has(Permissions.CatalogManage) ? "Products.NeedOnline" : "Products.NoPermission");

    public ObservableCollection<ProductRow> Rows { get; } = [];
    public ObservableCollection<CategoryOption> Categories { get; } = [];
    public IReadOnlyList<string> Units => DefaultUnits;

    public string Search { get => search; set => Set(ref search, value); }
    public string? Message { get => message; private set => Set(ref message, value); }

    public ProductRow? Selected
    {
        get => selected;
        set
        {
            if (!Set(ref selected, value)) return;
            if (value is not null) Edit(value.Product);
        }
    }

    public string FormTitle => Loc.T(editing is null ? "Products.New" : "Products.Edit");
    public bool IsEditing => editing is not null;

    public string NameAr { get => nameAr; set => Set(ref nameAr, value); }
    public string NameEn { get => nameEn; set => Set(ref nameEn, value); }
    public string Sku { get => sku; set => Set(ref sku, value); }
    public Guid? CategoryId { get => categoryId; set => Set(ref categoryId, value); }
    public string Unit { get => unit; set => Set(ref unit, value); }
    public string Price { get => price; set => Set(ref price, value); }
    public string Cost { get => cost; set => Set(ref cost, value); }
    public string ReorderLevel { get => reorderLevel; set => Set(ref reorderLevel, value); }
    public bool TrackStock { get => trackStock; set => Set(ref trackStock, value); }
    public bool IsActive { get => isActive; set => Set(ref isActive, value); }
    public bool IsWeighed { get => isWeighed; set => Set(ref isWeighed, value); }
    public string Barcodes { get => barcodes; private set => Set(ref barcodes, value); }
    public string NewBarcode { get => newBarcode; set => Set(ref newBarcode, value); }

    public AsyncRelayCommand SearchCommand { get; }
    public RelayCommand NewCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public AsyncRelayCommand GenerateBarcodeCommand { get; }
    public AsyncRelayCommand AddCategoryCommand { get; }

    public async Task LoadAsync()
    {
        OnPropertyChanged(nameof(CanManage));
        OnPropertyChanged(nameof(CannotManage));
        OnPropertyChanged(nameof(CannotManageText));
        if (!CanManage) return;

        await LoadCategoriesAsync();
        await LoadProductsAsync();
    }

    private async Task LoadCategoriesAsync()
    {
        var list = await s.Api.GetCategoriesAsync();
        var keep = CategoryId;
        Categories.Clear();
        Categories.Add(new CategoryOption(null, Loc.T("Products.NoCategory")));
        foreach (var c in list.Where(c => c.IsActive).OrderBy(c => c.DisplayName))
            Categories.Add(new CategoryOption(c.Id, c.DisplayName));
        CategoryId = keep;
    }

    private async Task LoadProductsAsync(Guid? select = null)
    {
        var list = await s.Api.GetProductsAsync(Search);
        var names = Categories.Where(c => c.Id is not null).ToDictionary(c => c.Id!.Value, c => c.Name);
        Rows.Clear();
        foreach (var p in list)
            Rows.Add(new ProductRow(p, p.CategoryId is { } id && names.TryGetValue(id, out var n) ? n : ""));
        Message = Loc.F("Products.Count", Rows.Count);

        if (select is { } wanted)
        {
            selected = Rows.FirstOrDefault(r => r.Product.Id == wanted);
            OnPropertyChanged(nameof(Selected));
        }
    }

    private void StartNew()
    {
        selected = null;
        OnPropertyChanged(nameof(Selected));
        editing = null;
        NameAr = NameEn = Sku = Price = Cost = NewBarcode = Barcodes = "";
        CategoryId = null;
        Unit = "pcs";
        ReorderLevel = "0";
        TrackStock = true;
        IsActive = true;
        IsWeighed = false;
        FormChanged();
    }

    private void Edit(ProductDto p)
    {
        editing = p;
        var ar = p.Translations.FirstOrDefault(t => t.Culture == "ar")?.Value;
        NameAr = ar ?? "";
        NameEn = p.Name;
        Sku = p.Sku;
        CategoryId = p.CategoryId;
        Unit = p.Unit;
        Price = p.Price.ToString("0.##");
        Cost = p.Cost.ToString("0.##");
        ReorderLevel = p.ReorderLevel.ToString("0.##");
        TrackStock = p.TrackStock;
        IsActive = p.IsActive;
        IsWeighed = p.IsWeighed;
        Barcodes = string.Join(", ", p.Barcodes);
        NewBarcode = "";
        FormChanged();
    }

    private void FormChanged()
    {
        OnPropertyChanged(nameof(FormTitle));
        OnPropertyChanged(nameof(IsEditing));
        GenerateBarcodeCommand.RaiseCanExecuteChanged();
    }

    private async Task SaveAsync()
    {
        var ar = NameAr.Trim();
        var en = NameEn.Trim();
        if (ar.Length == 0 && en.Length == 0) { s.Dialogs.Error(Loc.T("Products.NameRequired")); return; }
        if (!ShiftViewModel.TryAmount(Price, out var priceValue) || priceValue < 0) { s.Dialogs.Error(Loc.T("Products.InvalidPrice")); return; }
        decimal costValue = 0, reorderValue = 0;
        if (Cost.Trim().Length > 0 && (!ShiftViewModel.TryAmount(Cost, out costValue) || costValue < 0)) { s.Dialogs.Error(Loc.T("Products.InvalidCost")); return; }
        if (ReorderLevel.Trim().Length > 0 && (!ShiftViewModel.TryAmount(ReorderLevel, out reorderValue) || reorderValue < 0)) { s.Dialogs.Error(Loc.T("Error.InvalidAmount")); return; }

        var barcode = NewBarcode.Trim();
        var skuValue = Sku.Trim();
        if (skuValue.Length == 0) skuValue = barcode.Length > 0 ? barcode : "P" + DateTime.Now.ToString("yyMMddHHmmss");

        // Keep translations in other languages; set or clear the Arabic one.
        var translations = (editing?.Translations ?? []).Where(t => t.Culture != "ar")
            .Select(t => new Translation { Culture = t.Culture, Value = t.Value }).ToList();
        if (ar.Length > 0) translations.Add(new Translation { Culture = "ar", Value = ar });

        var e = editing;
        var body = new SaveProductBody(
            skuValue, en.Length > 0 ? en : ar, translations, CategoryId, string.IsNullOrWhiteSpace(Unit) ? "pcs" : Unit.Trim(),
            priceValue, costValue, e?.TaxRate, TrackStock, reorderValue, IsActive, IsWeighed,
            e?.ScaleCode, e?.TrackExpiry ?? false, e?.ParentProductId, e?.Size, e?.Color,
            e?.PartNumber, e?.Compatibility, e?.TrackSerial ?? false, e?.WarrantyMonths ?? 0,
            e is null && barcode.Length > 0 ? [barcode] : null);

        ProductDto saved;
        if (e is null)
        {
            saved = await s.Api.CreateProductAsync(body);
        }
        else
        {
            saved = await s.Api.UpdateProductAsync(e.Id, body);
            if (barcode.Length > 0 && !saved.Barcodes.Contains(barcode))
            {
                await s.Api.AddBarcodeAsync(saved.Id, barcode);
                saved = saved with { Barcodes = [.. saved.Barcodes, barcode] };
            }
        }

        await LoadProductsAsync(select: saved.Id);
        Edit(saved);
        Message = Loc.F("Products.Saved", saved.DisplayName);
        _ = Task.Run(() => s.Sync.SyncNowAsync(pullCatalog: true));
    }

    private async Task GenerateBarcodeAsync()
    {
        if (editing is null) return;
        var result = await s.Api.GenerateBarcodeAsync(editing.Id);
        var updated = editing with { Barcodes = [.. editing.Barcodes, result.Code] };
        await LoadProductsAsync(select: updated.Id);
        Edit(updated);
        Message = Loc.F("Products.BarcodeAdded", result.Code);
        _ = Task.Run(() => s.Sync.SyncNowAsync(pullCatalog: true));
    }

    private async Task AddCategoryAsync()
    {
        var name = s.Dialogs.Prompt(Loc.T("Products.AddCategory"), Loc.T("Products.CategoryName"))?.Trim();
        if (string.IsNullOrEmpty(name)) return;

        var created = await s.Api.CreateCategoryAsync(
            new SaveCategoryBody(name, [new Translation { Culture = "ar", Value = name }]));
        await LoadCategoriesAsync();
        CategoryId = created.Id;
        _ = Task.Run(() => s.Sync.SyncNowAsync(pullCatalog: true));
    }
}
