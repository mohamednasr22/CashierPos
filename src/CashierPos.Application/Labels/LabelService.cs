using System.Globalization;
using System.Text;
using CashierPos.Domain.Barcodes;

namespace CashierPos.Application.Labels;

public sealed record LabelItem(string Name, decimal Price, string Barcode);

/// <summary>
/// Price / shelf labels in ZPL for Zebra-compatible label printers (about 50 × 30 mm at 203 dpi).
/// ^CI28 switches the printer to UTF-8. Arabic text needs an Arabic TTF font loaded on the printer
/// (select it with ^A@); otherwise print the English name.
/// </summary>
public static class LabelService
{
    public static string ToZpl(IEnumerable<LabelItem> labels, string currency, int copies = 1)
    {
        copies = Math.Clamp(copies, 1, 999);
        var sb = new StringBuilder();
        foreach (var label in labels)
        {
            var price = label.Price.ToString("0.00", CultureInfo.InvariantCulture);
            sb.Append("^XA^CI28\n");
            sb.Append(CultureInfo.InvariantCulture, $"^FO20,15^A0N,26,26^FB360,1,0,L^FD{Escape(label.Name)}^FS\n");
            sb.Append(CultureInfo.InvariantCulture, $"^FO20,48^A0N,36,36^FD{price} {Escape(currency)}^FS\n");
            sb.Append(Ean13.IsValid(label.Barcode)
                ? $"^FO40,95^BY2^BEN,60,Y,N^FD{label.Barcode[..12]}^FS\n"
                : $"^FO40,95^BY2^BCN,60,Y,N,N^FD{Escape(label.Barcode)}^FS\n");
            sb.Append(CultureInfo.InvariantCulture, $"^PQ{copies}^XZ\n");
        }
        return sb.ToString();
    }

    private static string Escape(string value) => value.Replace("^", " ").Replace("~", " ");
}
