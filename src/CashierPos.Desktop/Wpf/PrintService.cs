using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CashierPos.Application.Contracts;
using CashierPos.Desktop.Localization;
using CashierPos.Desktop.Services;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Sales;
using CashierPos.Domain.Settings;

namespace CashierPos.Desktop.Wpf;

/// <summary>
/// Prints receipts, kitchen tickets and shift reports through Windows printing (any thermal printer with a Windows driver).
/// WPF lays out Arabic text correctly, so receipts are printed right-to-left when the terminal is in Arabic.
/// </summary>
public sealed class PrintService(TerminalConfig config, IDialogService dialogs) : IPrintService
{
    private const double PaperWidth = 280; // ≈ 72 mm printable width of 80 mm paper

    public void Receipt(Invoice invoice, StoreSettings settings)
    {
        var doc = NewDocument();
        // Saudi ZATCA: the receipt is a simplified tax invoice with the seller's VAT number and the e-invoice QR.
        var einvoice = settings.ZatcaEnabled ? ZatcaTerminal.Find(invoice.Id) : null;
        Center(doc, settings.StoreName, 18, bold: true);
        if (!string.IsNullOrWhiteSpace(settings.ReceiptHeader)) Center(doc, settings.ReceiptHeader, 12);
        if (settings.ZatcaEnabled && settings.EInvoicing is { } seller)
        {
            Center(doc, Loc.T(invoice.IsReturn ? "Receipt.CreditNote" : "Receipt.SimplifiedTaxInvoice"), 15, bold: true);
            Center(doc, $"{Loc.T("Receipt.VatNumber")}: {seller.VatNumber}", 12);
        }
        Rule(doc);

        Pair(doc, Loc.T("Receipt.Invoice"), invoice.Number);
        Pair(doc, Loc.T("Receipt.Date"), invoice.IssuedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        Pair(doc, Loc.T("Receipt.Cashier"), invoice.CashierName);
        if (invoice.OrderType == OrderType.DineIn && invoice.TableNumber is { } table)
            Pair(doc, Loc.T("Sales.DineIn"), Loc.F("Sales.TableLabel", table));
        if (invoice.OrderType == OrderType.Takeaway && invoice.OrderNumber is { } number)
            Center(doc, Loc.F("Sales.OrderLabel", number), 22, bold: true);
        if (!string.IsNullOrWhiteSpace(invoice.CustomerName))
            Pair(doc, Loc.T("Sales.Customer").TrimEnd('…'), invoice.CustomerName);
        Rule(doc);

        foreach (var line in invoice.Lines)
        {
            doc.Blocks.Add(new Paragraph(new Run(line.ProductName)) { Margin = new Thickness(0, 4, 0, 0), FontWeight = FontWeights.SemiBold });
            Pair(doc, $"  {line.Quantity:0.###} × {line.UnitPrice:N2}", line.LineTotal.ToString("N2"));
            if (line.Discount != 0) Pair(doc, "  " + Loc.T("Sales.Discount"), "-" + Math.Abs(line.Discount).ToString("N2"));
            if (!string.IsNullOrWhiteSpace(line.Note)) doc.Blocks.Add(new Paragraph(new Run("  " + line.Note)) { FontStyle = FontStyles.Italic, Margin = new Thickness(0) });
        }
        Rule(doc);

        Pair(doc, Loc.T("Sales.Subtotal"), invoice.Subtotal.ToString("N2"));
        if (invoice.DiscountTotal != 0) Pair(doc, Loc.T("Sales.Discount"), "-" + Math.Abs(invoice.DiscountTotal).ToString("N2"));
        Pair(doc, Loc.T("Sales.Tax"), invoice.TaxTotal.ToString("N2"));
        Pair(doc, Loc.T("Sales.Total"), $"{invoice.Total:N2} {settings.Currency}", size: 18, bold: true);
        foreach (var p in invoice.Payments) Pair(doc, Loc.T("Pay." + p.Method), p.Amount.ToString("N2"));
        if (invoice.Change > 0) Pair(doc, Loc.T("Receipt.Change"), invoice.Change.ToString("N2"));
        Rule(doc);
        if (einvoice is not null) QrCode(doc, einvoice.Qr);
        Center(doc, string.IsNullOrWhiteSpace(settings.ReceiptFooter) ? Loc.T("Receipt.ThankYou") : settings.ReceiptFooter, 12);

        Print(doc, config.ReceiptPrinter, $"Receipt {invoice.Number}", extraHeight: einvoice is null ? 0 : 200);
    }

    public void KitchenTicket(KitchenTicketDto ticket, StoreSettings settings)
    {
        var doc = NewDocument();
        Center(doc, Loc.T("Receipt.Kitchen"), 14, bold: true);
        Center(doc, ticket.Label, 26, bold: true);
        Center(doc, (ticket.SentAt ?? DateTimeOffset.Now).ToLocalTime().ToString("HH:mm"), 12);
        Rule(doc);
        foreach (var line in ticket.Lines)
        {
            doc.Blocks.Add(new Paragraph(new Run($"{line.Quantity:0.###} × {line.ProductName}")) { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0) });
            var extra = string.Join(" · ", new[] { line.Modifiers, line.Note }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (extra.Length > 0) doc.Blocks.Add(new Paragraph(new Run("   " + extra)) { FontSize = 15, FontStyle = FontStyles.Italic, Margin = new Thickness(0) });
        }
        Rule(doc);

        var printer = string.IsNullOrWhiteSpace(config.KitchenPrinter) ? config.ReceiptPrinter : config.KitchenPrinter;
        Print(doc, printer, $"Kitchen {ticket.Label}");
    }

    public void ShiftReport(ShiftReportDto report, StoreSettings settings, bool closing)
    {
        var doc = NewDocument();
        Center(doc, settings.StoreName, 16, bold: true);
        Center(doc, Loc.T(closing ? "Receipt.ZReport" : "Receipt.XReport"), 15, bold: true);
        Rule(doc);
        Pair(doc, Loc.T("Receipt.Cashier"), report.UserName);
        Pair(doc, Loc.T("Shift.OpenedAt"), report.OpenedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        if (report.ClosedAt is { } closed) Pair(doc, Loc.T("Common.Close"), closed.ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
        Rule(doc);
        Pair(doc, Loc.T("Shift.Invoices"), report.InvoiceCount.ToString());
        Pair(doc, Loc.T("Sales.Subtotal"), report.GrossSales.ToString("N2"));
        Pair(doc, Loc.T("Sales.Discount"), report.Discounts.ToString("N2"));
        Pair(doc, Loc.T("Sales.Tax"), report.Tax.ToString("N2"));
        Pair(doc, Loc.T("Shift.Returns"), report.Returns.ToString("N2"));
        Pair(doc, Loc.T("Shift.Net"), report.NetSales.ToString("N2"), bold: true);
        Rule(doc);
        foreach (var (method, amount) in report.ByPaymentMethod) Pair(doc, Loc.T("Pay." + method), amount.ToString("N2"));
        Pair(doc, Loc.T("Shift.OpeningCash"), report.OpeningCash.ToString("N2"));
        Pair(doc, Loc.T("Shift.Expected"), report.ExpectedCash.ToString("N2"), bold: true);
        if (report.CountedCash is { } counted) Pair(doc, Loc.T("Shift.CountedCash"), counted.ToString("N2"));
        if (report.Difference is { } diff) Pair(doc, Loc.T("Shift.Difference"), diff.ToString("N2"), bold: true);

        Print(doc, config.ReceiptPrinter, closing ? "Z report" : "X report");
    }

    private static FlowDocument NewDocument() => new()
    {
        PageWidth = PaperWidth,
        ColumnWidth = PaperWidth,
        PagePadding = new Thickness(6),
        FontFamily = new FontFamily("Arial"),
        FontSize = 13,
        FlowDirection = Loc.Instance.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
    };

    private static void Center(FlowDocument doc, string text, double size, bool bold = false) =>
        doc.Blocks.Add(new Paragraph(new Run(text))
        {
            TextAlignment = TextAlignment.Center,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            Margin = new Thickness(0, 2, 0, 2),
        });

    private static void Rule(FlowDocument doc) =>
        doc.Blocks.Add(new BlockUIContainer(new Border { BorderBrush = Brushes.Black, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 4, 0, 4) }));

    private static void Pair(FlowDocument doc, string left, string right, double size = 13, bool bold = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var weight = bold ? FontWeights.Bold : FontWeights.Normal;
        var l = new TextBlock { Text = left, FontSize = size, FontWeight = weight, TextTrimming = TextTrimming.CharacterEllipsis };
        var r = new TextBlock { Text = right, FontSize = size, FontWeight = weight, Margin = new Thickness(8, 0, 0, 0) };
        Grid.SetColumn(r, 1);
        grid.Children.Add(l);
        grid.Children.Add(r);
        doc.Blocks.Add(new BlockUIContainer(grid) { Margin = new Thickness(0) });
    }

    /// <summary>The ZATCA QR (base64 TLV text) as a square image, centred.</summary>
    private static void QrCode(FlowDocument doc, string text)
    {
        using var generator = new QRCoder.QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCoder.QRCodeGenerator.ECCLevel.M);
        var png = new QRCoder.PngByteQRCode(data).GetGraphic(6);

        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();

        var view = new Image { Source = image, Width = 170, Height = 170, Margin = new Thickness(0, 6, 0, 6) };
        RenderOptions.SetBitmapScalingMode(view, BitmapScalingMode.NearestNeighbor);
        doc.Blocks.Add(new BlockUIContainer(view) { TextAlignment = TextAlignment.Center });
    }

    private void Print(FlowDocument doc, string printerName, string description, double extraHeight = 0)
    {
        try
        {
            var dialog = new PrintDialog();
            var queue = FindQueue(printerName);
            if (queue is not null) dialog.PrintQueue = queue;

            // Continuous paper: make the page as long as the content.
            doc.PageHeight = Math.Max(400, doc.Blocks.Count * 24 + 80 + extraHeight);
            IDocumentPaginatorSource source = doc;
            dialog.PrintDocument(source.DocumentPaginator, description);
        }
        catch (Exception ex)
        {
            dialogs.Error($"{description}: {ex.Message}");
        }
    }

    private static PrintQueue? FindQueue(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var server = new LocalPrintServer();
        var queues = server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]);
        return queues.FirstOrDefault(q =>
            string.Equals(q.FullName, name, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
