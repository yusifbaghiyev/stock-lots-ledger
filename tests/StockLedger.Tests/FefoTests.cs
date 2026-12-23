using StockLedger.Domain;
using StockLedger.Posting;

namespace StockLedger.Tests;

public class FefoTests
{
    private static readonly Guid Tea = Guid.NewGuid();
    private static readonly DateOnly Monday = new(2027, 1, 4);
    private static readonly DateOnly Tuesday = new(2027, 1, 5);

    private static LedgerBatch Batch() =>
        new(new LedgerContext(DocumentType.Sale, Guid.NewGuid(), "S-000001", Tuesday, EntryKind.Posting));

    [Fact]
    public void The_earliest_expiry_goes_first_whatever_came_in_first()
    {
        var later = LotTests.Received(120m, 180.00m, Tea, Monday, expiry: new DateOnly(2027, 3, 1));
        var sooner = LotTests.Received(60m, 96.00m, Tea, Tuesday, expiry: new DateOnly(2027, 1, 15));

        Assert.Equal([sooner, later], Fefo.Order([later, sooner]));
    }

    [Fact]
    public void Lots_with_a_date_go_first_then_the_oldest_receipt()
    {
        var older = LotTests.Received(4m, 4.00m, Tea, Monday);
        var newer = LotTests.Received(4m, 4.00m, Tea, Tuesday);
        var dated = LotTests.Received(3m, 3.00m, Tea, Tuesday, expiry: new DateOnly(2027, 2, 1));

        Assert.Equal([dated, older, newer], Fefo.Order([newer, older, dated]));
    }

    [Fact]
    public void A_take_spans_lots_and_costs_each_one_exactly()
    {
        var a = LotTests.Received(120m, 180.00m, Tea, Monday, expiry: new DateOnly(2027, 3, 1));
        var b = LotTests.Received(60m, 96.00m, Tea, Tuesday, expiry: new DateOnly(2027, 1, 15));

        var cost = Fefo.TakeOut(Batch(), Guid.NewGuid(), Tea, 70m, [a, b]);

        // B empties completely (its whole 96.00), then 10 from A at 1.5000
        Assert.Equal(111.00m, cost);
        Assert.Equal((0m, 0.00m), (b.QuantityRemaining, b.CostRemaining));
        Assert.Equal((110m, 165.00m), (a.QuantityRemaining, a.CostRemaining));
    }

    [Fact]
    public void Another_products_lots_are_left_alone()
    {
        var tea = LotTests.Received(5m, 5.00m, Tea);
        var sugar = LotTests.Received(5m, 10.00m);

        Fefo.TakeOut(Batch(), Guid.NewGuid(), Tea, 2m, [sugar, tea]);

        Assert.Equal((3m, 5m), (tea.QuantityRemaining, sugar.QuantityRemaining));
    }

    [Fact]
    public void A_shortage_names_every_short_product_with_the_numbers()
    {
        var sugar = Guid.NewGuid();
        var salt = Guid.NewGuid();
        var lots = new[] { LotTests.Received(5m, 5.00m, Tea), LotTests.Received(1m, 1.00m, sugar), LotTests.Received(9m, 9.00m, salt) };

        // Two lines of tea are added up before they are compared with the stock
        var error = Assert.Throws<ValidationException>(() =>
            Fefo.EnsureAvailable([(Tea, 3m), (Tea, 4m), (sugar, 2.5m), (salt, 9m)], lots));

        Assert.Equal(TradeErrors.InsufficientStock, error.Code);
        Assert.Equal([Tea.ToString(), sugar.ToString()], error.Errors.Keys);
        Assert.Equal(["needed:7.000", "available:5.000"], error.Errors[Tea.ToString()]);
        Assert.Equal(["needed:2.500", "available:1.000"], error.Errors[sugar.ToString()]);
    }
}
