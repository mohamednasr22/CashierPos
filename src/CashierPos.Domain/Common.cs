namespace CashierPos.Domain.Common;

public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>A value in one language, e.g. { Culture = "ar", Value = "مياه معدنية" }.</summary>
public sealed class Translation
{
    public string Culture { get; set; } = "";
    public string Value { get; set; } = "";
}

public static class TranslationExtensions
{
    public static string Pick(this IReadOnlyCollection<Translation>? translations, string culture, string fallback) =>
        translations?.FirstOrDefault(t => string.Equals(t.Culture, culture, StringComparison.OrdinalIgnoreCase))?.Value
        ?? fallback;
}

/// <summary>
/// A business-rule failure. <see cref="Code"/> is a localization key (see ErrorCodes);
/// the API translates it into the caller's language.
/// </summary>
public sealed class DomainException(string code, params object[] args) : Exception(code)
{
    public string Code { get; } = code;
    public object[] Args { get; } = args;
}

public static class ErrorCodes
{
    public const string NotFound = "Error.NotFound";
    public const string ShiftNotOpen = "Error.ShiftNotOpen";
    public const string ShiftAlreadyOpen = "Error.ShiftAlreadyOpen";
    public const string EmptyCart = "Error.EmptyCart";
    public const string InvalidQuantity = "Error.InvalidQuantity";
    public const string InvalidAmount = "Error.InvalidAmount";
    public const string InvalidDiscount = "Error.InvalidDiscount";
    public const string ProductNotFound = "Error.ProductNotFound";
    public const string ProductInactive = "Error.ProductInactive";
    public const string InsufficientStock = "Error.InsufficientStock";
    public const string PaymentInsufficient = "Error.PaymentInsufficient";
    public const string NonCashOverpayment = "Error.NonCashOverpayment";
    public const string ManagerApprovalRequired = "Error.ManagerApprovalRequired";
    public const string InvalidCredentials = "Error.InvalidCredentials";
    public const string ReturnQuantityExceeded = "Error.ReturnQuantityExceeded";
    public const string TableRequired = "Error.TableRequired";
    public const string TableNotAvailable = "Error.TableNotAvailable";
    public const string TakeawayMustBePaidFirst = "Error.TakeawayMustBePaidFirst";
    public const string UnsentItems = "Error.UnsentItems";
    public const string OrderAlreadyPaid = "Error.OrderAlreadyPaid";
    public const string OrderClosed = "Error.OrderClosed";
    public const string NothingToSend = "Error.NothingToSend";
    public const string InvalidOrderState = "Error.InvalidOrderState";
    public const string DuplicateBarcode = "Error.DuplicateBarcode";
    public const string DuplicateSku = "Error.DuplicateSku";
    public const string EInvoicingInvalid = "Error.EInvoicingInvalid";
    public const string DuplicateName = "Error.DuplicateName";
    public const string Concurrency = "Error.Concurrency";
}
