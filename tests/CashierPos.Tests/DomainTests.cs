using CashierPos.Domain.Barcodes;
using CashierPos.Domain.Common;
using CashierPos.Domain.Enums;
using CashierPos.Domain.Restaurant;

namespace CashierPos.Tests;

public class BarcodeTests
{
    [Theory]
    [InlineData("400638133393", 1)]
    [InlineData("622100000001", 0)]
    public void Ean13_check_digit(string first12, int expected) => Assert.Equal(expected, Ean13.CheckDigit(first12));

    [Fact]
    public void In_store_codes_are_valid_ean13_with_prefix_29()
    {
        var code = Ean13.InStore(42);
        Assert.StartsWith("29", code);
        Assert.True(Ean13.IsValid(code));
    }

    [Fact]
    public void Scale_barcode_with_weight()
    {
        var code = Ean13.Create("210000101250"); // item 00001, 1250 g
        Assert.True(ScaleBarcode.TryParse(code, "21", "22", out var scale));
        Assert.Equal("00001", scale!.ItemCode);
        Assert.Equal(1.25m, scale.WeightKg);
    }

    [Fact]
    public void Scale_barcode_with_price()
    {
        var code = Ean13.Create("220000203175"); // item 00002, 31.75
        Assert.True(ScaleBarcode.TryParse(code, "21", "22", out var scale));
        Assert.Equal(31.75m, scale!.Price);
    }

    [Fact]
    public void Normal_barcode_is_not_a_scale_barcode() =>
        Assert.False(ScaleBarcode.TryParse("4006381333931", "21", "22", out _));
}

public class RestaurantOrderTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private static RestaurantOrder Order(OrderType type)
    {
        var order = new RestaurantOrder { Type = type, OrderNumber = 42 };
        if (type == OrderType.DineIn) { order.TableId = Guid.NewGuid(); order.TableNumber = "5"; }
        order.AddLine(new RestaurantOrderLine { ProductId = Guid.NewGuid(), ProductName = "Latte", Quantity = 1, UnitPrice = 55 });
        return order;
    }

    [Fact]
    public void Takeaway_cannot_go_to_the_kitchen_before_payment()
    {
        var order = Order(OrderType.Takeaway);

        var ex = Assert.Throws<DomainException>(() => order.SendToKitchen(Now));
        Assert.Equal(ErrorCodes.TakeawayMustBePaidFirst, ex.Code);

        order.MarkPaid(Guid.NewGuid(), Now);
        order.SendToKitchen(Now);
        order.MarkReady(Now);
        order.MarkServed();

        Assert.Equal(RestaurantOrderStatus.Completed, order.Status);
        Assert.Equal("#42", order.KitchenLabel);
    }

    [Fact]
    public void Dine_in_is_paid_at_the_end_and_allows_more_rounds()
    {
        var order = Order(OrderType.DineIn);

        var ex = Assert.Throws<DomainException>(() => order.MarkPaid(Guid.NewGuid(), Now));
        Assert.Equal(ErrorCodes.UnsentItems, ex.Code);

        order.SendToKitchen(Now);
        order.MarkReady(Now);
        order.MarkServed();
        Assert.Equal(RestaurantOrderStatus.Served, order.Status);

        order.AddLine(new RestaurantOrderLine { ProductId = Guid.NewGuid(), ProductName = "Cake", Quantity = 1, UnitPrice = 40 });
        Assert.Equal(2, order.Lines[^1].Round);
        Assert.Equal(RestaurantOrderStatus.Open, order.Status);

        var sent = order.SendToKitchen(Now);
        Assert.Single(sent);

        order.MarkPaid(Guid.NewGuid(), Now);
        Assert.Equal(RestaurantOrderStatus.Completed, order.Status);
        Assert.Equal("Table 5", order.KitchenLabel);
    }

    [Fact]
    public void Order_type_can_switch_until_paid()
    {
        var order = Order(OrderType.DineIn);

        order.SwitchType(OrderType.Takeaway, null, null);
        Assert.Null(order.TableId);

        order.MarkPaid(Guid.NewGuid(), Now);
        var ex = Assert.Throws<DomainException>(() => order.SwitchType(OrderType.DineIn, Guid.NewGuid(), "3"));
        Assert.Equal(ErrorCodes.OrderAlreadyPaid, ex.Code);
    }

    [Fact]
    public void Dine_in_needs_a_table()
    {
        var order = Order(OrderType.Takeaway);
        var ex = Assert.Throws<DomainException>(() => order.SwitchType(OrderType.DineIn, null, null));
        Assert.Equal(ErrorCodes.TableRequired, ex.Code);
    }
}
