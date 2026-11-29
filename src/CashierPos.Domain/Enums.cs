namespace CashierPos.Domain.Enums;

public enum BusinessProfile
{
    Retail = 0,
    Restaurant = 1,
    ClothingAndToys = 2,
    Grocery = 3,
    SpareParts = 4,
    ElectricalAndFurniture = 5,
}

public enum OrderType
{
    Retail = 0,
    DineIn = 1,
    Takeaway = 2,
}

public enum PaymentMethod
{
    Cash = 0,
    Card = 1,
    Wallet = 2,
    StoreCredit = 3,
}

public enum InvoiceStatus
{
    Completed = 0,
    PartiallyReturned = 1,
    Returned = 2,
}

public enum StockMovementType
{
    Purchase = 0,
    Sale = 1,
    Return = 2,
    Adjustment = 3,
    TransferIn = 4,
    TransferOut = 5,
    RecipeConsumption = 6,
}

public enum PromotionType
{
    PercentOff = 0,
    AmountOff = 1,
    BuyXGetY = 2,
}

public enum PromotionScope
{
    Product = 0,
    Category = 1,
    Invoice = 2,
}

/// <summary>
/// Dine-in:  Open → InKitchen → Ready → Served (→ more rounds) → paid → Completed.
/// Takeaway: Open → paid → InKitchen → Ready → handed over → Completed.
/// </summary>
public enum RestaurantOrderStatus
{
    Open = 0,
    InKitchen = 1,
    Ready = 2,
    Served = 3,
    Completed = 4,
    Cancelled = 5,
}

public enum TableStatus
{
    Free = 0,
    Occupied = 1,
    Reserved = 2,
}
