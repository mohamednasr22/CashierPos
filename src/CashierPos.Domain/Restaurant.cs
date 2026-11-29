using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;

namespace CashierPos.Domain.Restaurant;

public sealed class DiningTable : Entity
{
    public string Number { get; set; } = "";
    public string? Area { get; set; }
    public int Seats { get; set; } = 4;
    public TableStatus Status { get; set; } = TableStatus.Free;
}

/// <summary>
/// A restaurant / café order. Two flows share one kitchen queue:
/// <list type="bullet">
/// <item>Dine-in: table → items → kitchen → serve (more rounds allowed) → pay at the end (bill can be split across payments).</item>
/// <item>Takeaway: optional name/phone → items → pay first → kitchen → ready, call the order number → handed over.</item>
/// </list>
/// The type can be switched any time before payment.
/// </summary>
public sealed class RestaurantOrder : Entity
{
    /// <summary>Daily running number shown on takeaway receipts and called out when ready (#42).</summary>
    public int OrderNumber { get; set; }
    public DateOnly BusinessDate { get; set; }
    public OrderType Type { get; set; } = OrderType.DineIn;
    public Guid? TableId { get; set; }
    public string? TableNumber { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public RestaurantOrderStatus Status { get; set; } = RestaurantOrderStatus.Open;
    public Guid CreatedById { get; set; }
    public Guid? InvoiceId { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public DateTimeOffset? SentToKitchenAt { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public List<RestaurantOrderLine> Lines { get; set; } = [];

    public bool IsPaid => InvoiceId is not null;
    public bool IsClosed => Status is RestaurantOrderStatus.Completed or RestaurantOrderStatus.Cancelled;
    /// <summary>What the kitchen ticket and screen show: "Table 5" or "#42".</summary>
    public string KitchenLabel => Type == OrderType.DineIn ? $"Table {TableNumber}" : $"#{OrderNumber}";

    public void AddLine(RestaurantOrderLine line)
    {
        EnsureNotClosed();
        if (IsPaid) throw new DomainException(ErrorCodes.OrderAlreadyPaid);
        if (line.Quantity <= 0) throw new DomainException(ErrorCodes.InvalidQuantity);

        var lastRound = Lines.Count == 0 ? 0 : Lines.Max(l => l.Round);
        var lastRoundSent = Lines.Count > 0 && Lines.Where(l => l.Round == lastRound).All(l => l.SentToKitchen);
        line.Round = lastRound == 0 ? 1 : lastRoundSent ? lastRound + 1 : lastRound;
        line.RestaurantOrderId = Id;
        Lines.Add(line);

        if (Status is RestaurantOrderStatus.Ready or RestaurantOrderStatus.Served)
            Status = RestaurantOrderStatus.Open;
    }

    public void SwitchType(OrderType newType, Guid? tableId, string? tableNumber)
    {
        EnsureNotClosed();
        if (IsPaid) throw new DomainException(ErrorCodes.OrderAlreadyPaid);
        if (newType == OrderType.Retail) throw new DomainException(ErrorCodes.InvalidOrderState);

        if (newType == OrderType.DineIn)
        {
            if (tableId is null) throw new DomainException(ErrorCodes.TableRequired);
            TableId = tableId;
            TableNumber = tableNumber;
        }
        else
        {
            TableId = null;
            TableNumber = null;
        }
        Type = newType;
    }

    /// <summary>Sends every line not yet sent and returns them for the kitchen ticket.</summary>
    public IReadOnlyList<RestaurantOrderLine> SendToKitchen(DateTimeOffset now)
    {
        EnsureNotClosed();
        if (Type == OrderType.Takeaway && !IsPaid) throw new DomainException(ErrorCodes.TakeawayMustBePaidFirst);

        var pending = Lines.Where(l => !l.SentToKitchen).ToList();
        if (pending.Count == 0) throw new DomainException(ErrorCodes.NothingToSend);

        foreach (var line in pending) line.SentToKitchen = true;
        Status = RestaurantOrderStatus.InKitchen;
        SentToKitchenAt = now;
        return pending;
    }

    public void MarkReady(DateTimeOffset now)
    {
        if (Status != RestaurantOrderStatus.InKitchen) throw new DomainException(ErrorCodes.InvalidOrderState);
        Status = RestaurantOrderStatus.Ready;
        ReadyAt = now;
    }

    /// <summary>Dine-in: food reached the table. Takeaway: handed to the customer, which completes the order.</summary>
    public void MarkServed()
    {
        if (Status != RestaurantOrderStatus.Ready) throw new DomainException(ErrorCodes.InvalidOrderState);
        Status = Type == OrderType.Takeaway && IsPaid ? RestaurantOrderStatus.Completed : RestaurantOrderStatus.Served;
    }

    public void EnsureCanPay()
    {
        EnsureNotClosed();
        if (IsPaid) throw new DomainException(ErrorCodes.OrderAlreadyPaid);
        if (Lines.Count == 0) throw new DomainException(ErrorCodes.EmptyCart);
        // Dine-in is billed at the end: everything ordered must have gone to the kitchen first.
        if (Type == OrderType.DineIn && Lines.Any(l => !l.SentToKitchen)) throw new DomainException(ErrorCodes.UnsentItems);
    }

    public void MarkPaid(Guid invoiceId, DateTimeOffset now)
    {
        EnsureCanPay();
        InvoiceId = invoiceId;
        PaidAt = now;
        if (Type == OrderType.DineIn) Status = RestaurantOrderStatus.Completed;
    }

    public void Cancel()
    {
        EnsureNotClosed();
        if (IsPaid) throw new DomainException(ErrorCodes.OrderAlreadyPaid);
        Status = RestaurantOrderStatus.Cancelled;
    }

    private void EnsureNotClosed()
    {
        if (IsClosed) throw new DomainException(ErrorCodes.OrderClosed);
    }
}

public sealed class RestaurantOrderLine : Entity
{
    public Guid RestaurantOrderId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal Quantity { get; set; }
    /// <summary>Product price plus any modifier extras, per unit.</summary>
    public decimal UnitPrice { get; set; }
    /// <summary>e.g. "no sugar, extra shot".</summary>
    public string? Modifiers { get; set; }
    public string? Note { get; set; }
    public int Round { get; set; } = 1;
    public bool SentToKitchen { get; set; }
}
