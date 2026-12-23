using StockLedger.Domain;

namespace StockLedger.Tests;

public class LotTests
{
    private static readonly DateOnly Day = new(2027, 1, 4);

    // A lot as it is after its receipt was posted: filled by the receipt's own movement
    internal static Lot Received(decimal quantity, decimal total, Guid? productId = null, DateOnly? received = null, DateOnly? expiry = null)
    {
        var lot = Lot.Receive(productId ?? Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), received ?? Day, expiry, quantity, total);
        lot.Apply(quantity, total);
        return lot;
    }

    [Fact]
    public void A_new_lot_is_empty_until_its_receipt_movement_fills_it()
    {
        var lot = Lot.Receive(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Day, null, 120m, 180.00m);

        Assert.Equal((120m, 0m, 0m), (lot.QuantityReceived, lot.QuantityRemaining, lot.CostRemaining));

        lot.Apply(120m, 180.00m);

        Assert.Equal((120m, 180.00m), (lot.QuantityRemaining, lot.CostRemaining));
    }

    [Fact]
    public void The_unit_cost_is_the_line_total_over_the_quantity_in_four_decimals()
    {
        Assert.Equal(1.5000m, Received(120m, 180.00m).UnitCost);
        Assert.Equal(0.3333m, Received(3m, 1.00m).UnitCost);
        Assert.Equal(0.6667m, Received(3m, 2.00m).UnitCost);
    }

    [Fact]
    public void A_partial_take_costs_the_quantity_times_the_unit_cost_rounded()
    {
        Assert.Equal(15.00m, Received(120m, 180.00m).CostOf(10m));
        Assert.Equal(0.33m, Received(3m, 1.00m).CostOf(1m));
        Assert.Equal(0.67m, Received(3m, 1.00m).CostOf(2m));
    }

    [Fact]
    public void The_take_that_empties_the_lot_costs_what_is_left()
    {
        var lot = Received(3m, 1.00m);
        var costs = new List<decimal>();
        for (var i = 0; i < 3; i++)
        {
            var cost = lot.CostOf(1m);
            lot.Apply(-1m, -cost);
            costs.Add(cost);
        }

        // 0.33 + 0.33 + 0.34: the last take gets exactly what was left
        Assert.Equal([0.33m, 0.33m, 0.34m], costs);
        Assert.Equal((0m, 0m), (lot.QuantityRemaining, lot.CostRemaining));
    }

    [Fact]
    public void A_partial_take_never_costs_more_than_what_is_left()
    {
        // 4 pieces for 0.02: each piece rounds up to 0.01, so the first two takes use the whole value
        var lot = Received(4m, 0.02m);
        lot.Apply(-1m, -lot.CostOf(1m));
        lot.Apply(-1m, -lot.CostOf(1m));

        Assert.Equal(0.00m, lot.CostOf(1m));
        Assert.Equal((2m, 0.00m), (lot.QuantityRemaining, lot.CostRemaining));
    }

    [Fact]
    public void A_lot_cannot_give_more_than_it_holds()
    {
        var lot = Received(5m, 5.00m);

        var error = Assert.Throws<DomainException>(() => lot.Apply(-6m, -5.00m));

        Assert.Equal(TradeErrors.InsufficientLotStock, error.Code);
        Assert.Equal(5m, lot.QuantityRemaining);
    }

    [Fact]
    public void An_empty_lot_cannot_keep_cost()
    {
        var lot = Received(3m, 1.00m);

        Assert.Throws<InvalidOperationException>(() => lot.Apply(-3m, -0.99m));
    }
}
