using CashierPos.Application.Contracts;
using CashierPos.Application.Pricing;
using CashierPos.Domain.Catalog;
using CashierPos.Domain.Restaurant;
using CashierPos.Domain.Sales;

namespace CashierPos.Application;

public static class Mapping
{
    public static InvoiceDto ToDto(this Invoice i) => new(
        i.Id, i.Number, i.IssuedAt, i.TerminalCode, i.CashierName,
        i.OrderType, i.TableNumber, i.OrderNumber, i.CustomerName,
        i.Status, i.IsReturn, i.OriginalInvoiceNumber,
        i.Subtotal, i.DiscountTotal, i.TaxTotal, i.Total, i.Paid, i.Change,
        i.AppliedPromotions,
        i.Lines.Select(l => new InvoiceLineDto(
            l.Id, l.ProductId, l.ProductName, l.Quantity, l.UnitPrice, l.Discount,
            l.TaxRate, l.TaxAmount, l.LineTotal, l.ReturnedQuantity, l.Note, l.SerialNumber)).ToList(),
        i.Payments.Select(p => new PaymentDto(p.Method, p.Amount, p.Reference)).ToList());

    public static RestaurantOrderDto ToDto(this RestaurantOrder o) => new(
        o.Id, o.OrderNumber, o.BusinessDate, o.Type, o.KitchenLabel, o.TableNumber,
        o.CustomerName, o.CustomerPhone, o.Status, o.IsPaid, o.InvoiceId,
        o.Lines.Sum(l => Money.Round(l.Quantity * l.UnitPrice)),
        o.CreatedAt,
        o.Lines.OrderBy(l => l.Round).ThenBy(l => l.CreatedAt).Select(l => new RestaurantOrderLineDto(
            l.Id, l.ProductId, l.ProductName, l.Quantity, l.UnitPrice, Money.Round(l.Quantity * l.UnitPrice),
            l.Modifiers, l.Note, l.Round, l.SentToKitchen)).ToList());

    public static ProductDto ToDto(this Product p, string culture) => new(
        p.Id, p.Sku, p.Name, p.DisplayName(culture), p.Translations, p.CategoryId,
        p.Unit, p.Price, p.Cost, p.TaxRate, p.TrackStock, p.ReorderLevel, p.IsActive,
        p.IsWeighed, p.ScaleCode, p.TrackExpiry, p.ParentProductId, p.Size, p.Color,
        p.PartNumber, p.Compatibility, p.TrackSerial, p.WarrantyMonths,
        p.Barcodes.Select(b => b.Code).ToList());
}
