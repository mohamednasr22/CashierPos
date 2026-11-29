using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;

namespace CashierPos.Domain.Inventory;

public sealed class Warehouse : Entity
{
    public string Name { get; set; } = "";
    public bool IsDefault { get; set; }
}

/// <summary>Cached on-hand quantity. <see cref="StockMovement"/> is the source of truth.</summary>
public sealed class StockLevel
{
    public Guid ProductId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal Quantity { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class StockMovement : Entity
{
    public Guid ProductId { get; set; }
    public Guid WarehouseId { get; set; }
    /// <summary>Positive = stock in, negative = stock out.</summary>
    public decimal Quantity { get; set; }
    public StockMovementType Type { get; set; }
    public string? Reference { get; set; }
    public string? Reason { get; set; }
    public Guid? UserId { get; set; }
    public string? BatchNo { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? SerialNumber { get; set; }
}
