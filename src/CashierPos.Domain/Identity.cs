using CashierPos.Domain.Common;

namespace CashierPos.Domain.Identity;

public static class Permissions
{
    public const string SalesCheckout = "sales.checkout";
    public const string SalesReturn = "sales.return";
    public const string SalesViewAll = "sales.view-all";
    public const string DiscountOverride = "discount.override";
    public const string ShiftManage = "shift.manage";
    public const string CatalogManage = "catalog.manage";
    public const string InventoryManage = "inventory.manage";
    public const string PromotionsManage = "promotions.manage";
    public const string ReportsView = "reports.view";
    public const string ReportsProfit = "reports.profit";
    public const string UsersManage = "users.manage";
    public const string SettingsManage = "settings.manage";
    public const string RestaurantOrders = "restaurant.orders";
    public const string RestaurantKitchen = "restaurant.kitchen";
    public const string RestaurantCancel = "restaurant.cancel";

    public static readonly IReadOnlyList<string> All =
    [
        SalesCheckout, SalesReturn, SalesViewAll, DiscountOverride, ShiftManage,
        CatalogManage, InventoryManage, PromotionsManage, ReportsView, ReportsProfit,
        UsersManage, SettingsManage, RestaurantOrders, RestaurantKitchen, RestaurantCancel,
    ];
}

public sealed class Role : Entity
{
    public string Name { get; set; } = "";
    public List<string> Permissions { get; set; } = [];
}

public sealed class AppUser : Entity
{
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    /// <summary>Short PIN for manager overrides at the till.</summary>
    public string? PinHash { get; set; }
    public Guid RoleId { get; set; }
    public Role? Role { get; set; }
    public string PreferredCulture { get; set; } = "ar";
    public bool IsActive { get; set; } = true;
}

public sealed class AuditLog : Entity
{
    public Guid? UserId { get; set; }
    public string UserName { get; set; } = "";
    public string TerminalCode { get; set; } = "";
    public string Action { get; set; } = "";
    public string? EntityName { get; set; }
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    /// <summary>SHA-256 hash of the previous audit row, forming a tamper-evident chain.</summary>
    public string PreviousHash { get; set; } = "";
    /// <summary>SHA-256 hash of this row's fields + PreviousHash.</summary>
    public string Hash { get; set; } = "";
}
