using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;

namespace CashierPos.Application.Contracts;

// ---------- Sales ----------

/// <summary>Give either ProductId or Barcode. Scale barcodes (weight/price embedded) are recognised automatically.</summary>
public sealed record CheckoutLineRequest(Guid? ProductId, string? Barcode, decimal Quantity = 1, string? Note = null, string? SerialNumber = null);

public sealed record PaymentRequest(PaymentMethod Method, decimal Amount, string? Reference = null);

public sealed record CheckoutRequest(
    List<CheckoutLineRequest> Lines,
    List<PaymentRequest> Payments,
    decimal ManualDiscountPercent = 0,
    string? CouponCode = null,
    string? ManagerPin = null,
    string? CustomerName = null,
    string? CustomerPhone = null);

public sealed record InvoiceLineDto(
    Guid Id, Guid ProductId, string ProductName, decimal Quantity, decimal UnitPrice, decimal Discount,
    decimal TaxRate, decimal TaxAmount, decimal LineTotal, decimal ReturnedQuantity, string? Note, string? SerialNumber);

public sealed record PaymentDto(PaymentMethod Method, decimal Amount, string? Reference);

public sealed record InvoiceDto(
    Guid Id, string Number, DateTimeOffset IssuedAt, string TerminalCode, string CashierName,
    OrderType OrderType, string? TableNumber, int? OrderNumber, string? CustomerName,
    InvoiceStatus Status, bool IsReturn, string? OriginalInvoiceNumber,
    decimal Subtotal, decimal DiscountTotal, decimal TaxTotal, decimal Total, decimal Paid, decimal Change,
    IReadOnlyList<string> AppliedPromotions, IReadOnlyList<InvoiceLineDto> Lines, IReadOnlyList<PaymentDto> Payments);

public sealed record ReturnLineRequest(Guid InvoiceLineId, decimal Quantity);

public sealed record ReturnRequest(List<ReturnLineRequest> Lines, PaymentMethod RefundMethod, string Reason);

// ---------- Shifts ----------

public sealed record OpenShiftRequest(decimal OpeningCash);

public sealed record CloseShiftRequest(decimal CountedCash);

public sealed record ShiftReportDto(
    Guid ShiftId, string UserName, string TerminalCode, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt,
    decimal OpeningCash, int InvoiceCount, int ReturnCount, decimal GrossSales, decimal Discounts, decimal Tax,
    decimal NetSales, decimal Returns, IReadOnlyDictionary<PaymentMethod, decimal> ByPaymentMethod,
    decimal ExpectedCash, decimal? CountedCash, decimal? Difference);

// ---------- Inventory ----------

public sealed record StockAdjustmentRequest(Guid ProductId, decimal Quantity, string Reason, Guid? WarehouseId = null);

public sealed record GoodsReceiptRequest(
    Guid ProductId, decimal Quantity, decimal UnitCost, Guid? WarehouseId = null,
    string? BatchNo = null, DateOnly? ExpiryDate = null, string? Reference = null);

public sealed record StockLevelDto(
    Guid ProductId, string ProductName, string Sku, Guid WarehouseId, string WarehouseName,
    decimal Quantity, decimal ReorderLevel, bool IsLow);

public sealed record StockMovementDto(
    Guid Id, DateTimeOffset CreatedAt, StockMovementType Type, decimal Quantity, string? Reference,
    string? Reason, string? BatchNo, DateOnly? ExpiryDate, string? SerialNumber);

// ---------- Restaurant ----------

public sealed record OrderLineRequest(Guid ProductId, decimal Quantity = 1, string? Modifiers = null, decimal ModifiersPrice = 0, string? Note = null);

public sealed record CreateOrderRequest(OrderType Type, Guid? TableId, string? CustomerName, string? CustomerPhone, List<OrderLineRequest>? Lines);

public sealed record SwitchOrderTypeRequest(OrderType Type, Guid? TableId);

public sealed record PayOrderRequest(List<PaymentRequest> Payments, decimal ManualDiscountPercent = 0, string? CouponCode = null, string? ManagerPin = null);

public sealed record RestaurantOrderLineDto(
    Guid Id, Guid ProductId, string ProductName, decimal Quantity, decimal UnitPrice, decimal LineTotal,
    string? Modifiers, string? Note, int Round, bool SentToKitchen);

public sealed record RestaurantOrderDto(
    Guid Id, int OrderNumber, DateOnly BusinessDate, OrderType Type, string Label, string? TableNumber,
    string? CustomerName, string? CustomerPhone, RestaurantOrderStatus Status, bool IsPaid, Guid? InvoiceId,
    decimal Total, DateTimeOffset CreatedAt, IReadOnlyList<RestaurantOrderLineDto> Lines);

public sealed record KitchenTicketLineDto(string ProductName, decimal Quantity, string? Modifiers, string? Note, int Round);

public sealed record KitchenTicketDto(Guid OrderId, string Label, OrderType Type, DateTimeOffset? SentAt, IReadOnlyList<KitchenTicketLineDto> Lines);

// ---------- Reports ----------

public sealed record SalesPeriodDto(string Period, DateOnly From, int InvoiceCount, decimal Gross, decimal Discounts, decimal Tax, decimal Net, decimal Returns);

public sealed record SalesSummaryDto(
    DateOnly From, DateOnly To, string GroupBy, int InvoiceCount, decimal Gross, decimal Discounts, decimal Tax,
    decimal Net, decimal Returns, decimal? Profit, IReadOnlyList<SalesPeriodDto> Periods,
    IReadOnlyDictionary<PaymentMethod, decimal> ByPaymentMethod, IReadOnlyDictionary<string, decimal> ByCashier,
    IReadOnlyDictionary<OrderType, decimal> ByOrderType);

public sealed record TopProductDto(Guid ProductId, string ProductName, decimal Quantity, decimal Revenue);

// ---------- Catalog ----------

public sealed record ProductDto(
    Guid Id, string Sku, string Name, string DisplayName, IReadOnlyList<Translation> Translations, Guid? CategoryId,
    string Unit, decimal Price, decimal Cost, decimal TaxRate, bool TrackStock, decimal ReorderLevel, bool IsActive,
    bool IsWeighed, string? ScaleCode, bool TrackExpiry, Guid? ParentProductId, string? Size, string? Color,
    string? PartNumber, string? Compatibility, bool TrackSerial, int WarrantyMonths, IReadOnlyList<string> Barcodes);

public sealed record LabelRequest(List<Guid> ProductIds, int Copies = 1);

// ---------- Sync (offline desktop terminals) ----------

public sealed record SyncCategoryDto(Guid Id, string Name, IReadOnlyList<Translation> Translations, Guid? ParentId, bool IsActive);

/// <summary>Manager PIN hashes let a terminal approve discounts while offline.</summary>
public sealed record SyncManagerDto(Guid Id, string UserName, string DisplayName, string PinHash);

public sealed record CatalogSnapshotDto(
    DateTimeOffset ServerTime,
    CashierPos.Domain.Settings.StoreSettings Settings,
    IReadOnlyList<SyncCategoryDto> Categories,
    IReadOnlyList<ProductDto> Products,
    IReadOnlyList<CashierPos.Domain.Promotions.Promotion> Promotions,
    IReadOnlyList<CashierPos.Domain.Restaurant.DiningTable> Tables,
    IReadOnlyList<SyncManagerDto> Managers);

public sealed record SyncShiftDto(
    Guid Id, Guid UserId, string UserName, string TerminalCode, DateTimeOffset OpenedAt, decimal OpeningCash,
    DateTimeOffset? ClosedAt, decimal? ExpectedCash, decimal? CountedCash, decimal? Difference);

public sealed record SyncInvoiceLineDto(
    Guid Id, Guid ProductId, string ProductName, string? Barcode, decimal Quantity, decimal UnitPrice, decimal Discount,
    decimal TaxRate, decimal TaxAmount, decimal LineTotal, string? Note, string? SerialNumber);

public sealed record SyncPaymentDto(Guid Id, PaymentMethod Method, decimal Amount, string? Reference);

public sealed record SyncInvoiceDto(
    Guid Id, string Number, string TerminalCode, Guid ShiftId, Guid CashierId, string CashierName, DateTimeOffset IssuedAt,
    OrderType OrderType, string? TableNumber, int? OrderNumber, string? CustomerName, string? CustomerPhone,
    decimal Subtotal, decimal DiscountTotal, decimal TaxTotal, decimal Total, decimal Paid, decimal Change,
    decimal ManualDiscountPercent, string? ApprovedBy, List<string> AppliedPromotions,
    List<SyncInvoiceLineDto> Lines, List<SyncPaymentDto> Payments, SyncEInvoiceDto? EInvoice = null);

/// <summary>The e-invoice the till issued with the sale (Saudi ZATCA): XML as issued, hash chain position and QR.</summary>
public sealed record SyncEInvoiceDto(
    Guid Uuid, long Counter, string PreviousHash, string Hash, string Qr, string Xml, bool Signed,
    CashierPos.Domain.EInvoicing.EInvoiceKind Kind, DateTimeOffset CreatedAt);

public sealed record SyncUploadRequest(string TerminalCode, List<SyncShiftDto> Shifts, List<SyncInvoiceDto> Invoices);

public sealed record SyncRejection(Guid Id, string Code);

public sealed record SyncUploadResult(IReadOnlyList<Guid> AcceptedShifts, IReadOnlyList<Guid> AcceptedInvoices, IReadOnlyList<SyncRejection> Rejected);
