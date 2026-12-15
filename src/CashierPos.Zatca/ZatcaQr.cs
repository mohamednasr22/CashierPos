using System.Text;

namespace CashierPos.Zatca;

/// <summary>
/// The QR code on Saudi receipts: tag-length-value fields, base64-encoded.
/// Phase 1 uses tags 1–5; Phase 2 (signed invoices) adds 6–9.
/// </summary>
public static class ZatcaQr
{
    public const byte SellerName = 1;
    public const byte VatNumber = 2;
    public const byte Timestamp = 3;
    public const byte Total = 4;
    public const byte VatTotal = 5;
    public const byte InvoiceHash = 6;
    public const byte Signature = 7;
    public const byte PublicKey = 8;
    /// <summary>For simplified invoices: the signature ZATCA's CA put on the terminal's certificate.</summary>
    public const byte CertificateSignature = 9;

    public static string Phase1(string sellerName, string vatNumber, string timestamp, decimal total, decimal vatTotal) =>
        Encode(BaseFields(sellerName, vatNumber, timestamp, total, vatTotal));

    public static string Phase2(
        string sellerName, string vatNumber, string timestamp, decimal total, decimal vatTotal,
        string invoiceHash, string signature, byte[] publicKey, byte[] certificateSignature)
    {
        var fields = BaseFields(sellerName, vatNumber, timestamp, total, vatTotal);
        fields.Add((InvoiceHash, Encoding.UTF8.GetBytes(invoiceHash)));
        fields.Add((Signature, Encoding.UTF8.GetBytes(signature)));
        fields.Add((PublicKey, publicKey));
        fields.Add((CertificateSignature, certificateSignature));
        return Encode(fields);
    }

    public static string Encode(IEnumerable<(byte Tag, byte[] Value)> fields)
    {
        using var buffer = new MemoryStream();
        foreach (var (tag, value) in fields)
        {
            if (value.Length > 255) throw new ArgumentException($"QR field {tag} is longer than 255 bytes.");
            buffer.WriteByte(tag);
            buffer.WriteByte((byte)value.Length);
            buffer.Write(value);
        }
        return Convert.ToBase64String(buffer.ToArray());
    }

    public static IReadOnlyList<(byte Tag, byte[] Value)> Decode(string base64)
    {
        var bytes = Convert.FromBase64String(base64);
        var fields = new List<(byte, byte[])>();
        var i = 0;
        while (i + 2 <= bytes.Length)
        {
            var tag = bytes[i];
            var length = bytes[i + 1];
            if (i + 2 + length > bytes.Length) throw new FormatException("Truncated QR field.");
            fields.Add((tag, bytes[(i + 2)..(i + 2 + length)]));
            i += 2 + length;
        }
        return fields;
    }

    private static List<(byte, byte[])> BaseFields(string sellerName, string vatNumber, string timestamp, decimal total, decimal vatTotal) =>
    [
        (SellerName, Encoding.UTF8.GetBytes(sellerName)),
        (VatNumber, Encoding.UTF8.GetBytes(vatNumber)),
        (Timestamp, Encoding.UTF8.GetBytes(timestamp)),
        (Total, Encoding.UTF8.GetBytes(ZatcaXml.Amount(total))),
        (VatTotal, Encoding.UTF8.GetBytes(ZatcaXml.Amount(vatTotal))),
    ];
}
