using StockLedger.Domain;
using static StockLedger.Tests.TradeKit;

namespace StockLedger.Tests;

[Collection(DatabaseCollection.Name)]
public class SaleTests(Database database)
{
    private readonly TradeKit _kit = new(database);

    // Tea in boxes of 12 at 2.10 a piece: lot A came first and expires later, lot B came later and expires sooner
    private async Task<(Guid Tea, Guid Box)> TwoLotsOfTeaAsync()
    {
        var (tea, box) = await _kit.ProductAsync(salePrice: 2.10m, tracksExpiry: true, packaging: "qutu", factor: 12);
        await _kit.ReceiveAsync(null, [ReceiptLine(tea, 10, 18.00m, box, new DateOnly(2027, 3, 1))], date: Today.AddDays(-1));
        await _kit.ReceiveAsync(null, [ReceiptLine(tea, 5, 19.20m, box, new DateOnly(2027, 1, 15))]);
        return (tea, box!.Value);
    }

    [Fact]
    public async Task A_sale_takes_the_earliest_expiry_first_at_lot_cost_and_leaves_the_unpaid_part_as_debt()
    {
        var cash = await _kit.AccountAsync();
        var (tea, _) = await TwoLotsOfTeaAsync();
        var customer = await _kit.CustomerAsync();

        // 70 pieces x 2.10 = 147.00 with 100.00 paid in cash
        var (id, posted) = await _kit.SellAsync(customer, [SaleLine(tea, 70)], [Payment(cash, 100m)]);

        Assert.Matches(@"^S-\d{6}$", posted.Number);
        Assert.Equal((47.00m, false), (posted.BalanceAfter, posted.CreditLimitExceeded));
        var sale = await _kit.SaleAsync(id);
        Assert.Equal((DocumentStatus.Posted, 147.00m, 100.00m, 111.00m), (sale.Status, sale.Total, sale.PaidTotal, sale.CostTotal));
        Assert.Equal((0m, 47.00m), (sale.BalanceBefore, sale.BalanceAfter));
        var line = Assert.Single(sale.Lines);
        Assert.Equal((2.10m, 2.10m, false, 111.00m), (line.ListPrice, line.UnitPrice, line.PriceChanged, line.CostAmount));

        // Lot B empties (its whole 96.00), then 10 pieces leave lot A at 1.5000
        var taken = (await _kit.MovementsAsync(tea)).Where(m => m.DocumentId == id).Select(m => (m.Quantity, m.CostAmount));
        Assert.Equal([(-60m, -96.00m), (-10m, -15.00m)], taken.Order());
        var remaining = Assert.Single(await _kit.LotsAsync(tea));
        Assert.Equal((new DateOnly(2027, 3, 1), 110m, 165.00m), (remaining.ExpiryDate, remaining.QuantityRemaining, remaining.CostRemaining));

        Assert.Equal(47.00m, await _kit.BalanceAsync(customer));
        Assert.Equal([-100.00m, 147.00m], (await _kit.EntriesAsync(customer)).Select(e => e.Amount).Order());
        Assert.Equal(100m, await _kit.CashAsync(cash));
    }

    [Fact]
    public async Task Rounding_never_loses_a_qepik()
    {
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 3, 0.3333m)]); // 3 pieces for 1.00 in all
        var customer = await _kit.CustomerAsync();

        var costs = new List<decimal>();
        for (var i = 0; i < 3; i++)
        {
            var (id, _) = await _kit.SellAsync(customer, [SaleLine(product, 1)]);
            costs.Add((await _kit.SaleAsync(id)).CostTotal);
        }

        Assert.Equal([0.33m, 0.33m, 0.34m], costs);
        var lot = Assert.Single(await _kit.LotsAsync(product, includeEmpty: true));
        Assert.Equal((0m, 0m), (lot.QuantityRemaining, lot.CostRemaining));
    }

    [Fact]
    public async Task A_sale_may_also_pay_old_debt_but_never_leave_an_advance()
    {
        var cash = await _kit.AccountAsync();
        var (product, _) = await _kit.ProductAsync(salePrice: 2.00m);
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 400, 1m)]);
        var customer = await _kit.CustomerAsync();
        await _kit.SellAsync(customer, [SaleLine(product, 150)]); // an old debt of 300

        // Debt 300, sale 200, paid 600: the balance would be -100
        var advance = await _kit.DraftSaleAsync(customer, [SaleLine(product, 100)], [Payment(cash, 600m)]);
        Assert.Equal(TradeErrors.OverpaymentNotAllowed, await CodeOf(_kit.PostSaleAsync(advance)));
        Assert.Equal(250m, await _kit.OnHandAsync(product));

        var (_, posted) = await _kit.SellAsync(customer, [SaleLine(product, 100)], [Payment(cash, 350m)]);
        Assert.Equal(150.00m, posted.BalanceAfter);
        Assert.Equal(150.00m, await _kit.BalanceAsync(customer));
    }

    [Fact]
    public async Task Exceeding_the_credit_limit_warns_but_posts()
    {
        var (product, _) = await _kit.ProductAsync(salePrice: 10m);
        var (other, _) = await _kit.ProductAsync(salePrice: 47m);
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 20, 5m), ReceiptLine(other, 1, 30m)]);
        var customer = await _kit.CustomerAsync(creditLimit: 100m);
        var (_, within) = await _kit.SellAsync(customer, [SaleLine(other, 1)]);
        Assert.Equal((47.00m, false), (within.BalanceAfter, within.CreditLimitExceeded));

        var (_, posted) = await _kit.SellAsync(customer, [SaleLine(product, 8)]); // 80.00 unpaid -> 127.00

        Assert.Equal((127.00m, true), (posted.BalanceAfter, posted.CreditLimitExceeded));
        Assert.Equal(127.00m, await _kit.BalanceAsync(customer));
    }

    [Fact]
    public async Task A_box_is_priced_from_the_piece_and_a_price_changed_by_hand_is_marked()
    {
        var (tea, box) = await TwoLotsOfTeaAsync();
        var customer = await _kit.CustomerAsync();

        // A box lists at round(2.10 x 12) = 25.20
        var (id, _) = await _kit.SellAsync(customer, [SaleLine(tea, 1, packaging: box), SaleLine(tea, 1, 24.00m, box)]);

        var lines = (await _kit.SaleAsync(id)).Lines.OrderBy(l => l.LineNo).ToList();
        Assert.Equal((25.20m, 25.20m, false, 12m), (lines[0].ListPrice, lines[0].UnitPrice, lines[0].PriceChanged, lines[0].QuantityBase));
        Assert.Equal((25.20m, 24.00m, true, 24.00m), (lines[1].ListPrice, lines[1].UnitPrice, lines[1].PriceChanged, lines[1].LineTotal));
    }

    [Fact]
    public async Task A_draft_written_at_an_old_price_is_not_posted_silently()
    {
        var (product, _) = await _kit.ProductAsync(salePrice: 2.10m);
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 10, 1m)]);
        var draft = await _kit.DraftSaleAsync(await _kit.CustomerAsync(), [SaleLine(product, 2)]);

        await _kit.ChangeAsync<Product>(product, p => p.Update(new ProductData(p.Name, p.BaseUnitId, SalePrice: 2.30m, p.TracksExpiry)));

        Assert.Equal(TradeErrors.SalePriceChanged, await CodeOf(_kit.PostSaleAsync(draft)));
        Assert.Equal(10m, await _kit.OnHandAsync(product));
    }

    [Fact]
    public async Task A_refused_sale_changes_nothing_and_gives_its_number_back()
    {
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 1m)]);
        var customer = await _kit.CustomerAsync();
        var (_, first) = await _kit.SellAsync(customer, [SaleLine(product, 1)]);

        var tooMuch = await _kit.DraftSaleAsync(customer, [SaleLine(product, 3), SaleLine(product, 2)]);
        var shortage = await Assert.ThrowsAsync<ValidationException>(() => _kit.PostSaleAsync(tooMuch));
        Assert.Equal(TradeErrors.InsufficientStock, shortage.Code);
        Assert.Equal(["needed:5.000", "available:4.000"], shortage.Errors[product.ToString()]);

        var noCustomer = await _kit.DraftSaleAsync(null, [SaleLine(product, 1)]);
        Assert.Equal(TradeErrors.CustomerRequired, await CodeOf(_kit.PostSaleAsync(noCustomer)));
        var notCustomer = await _kit.DraftSaleAsync(await _kit.SupplierAsync(), [SaleLine(product, 1)]);
        Assert.Equal(TradeErrors.NotACustomer, await CodeOf(_kit.PostSaleAsync(notCustomer)));

        Assert.Equal(4m, await _kit.OnHandAsync(product));
        Assert.Equal(2.10m, await _kit.BalanceAsync(customer));
        var (_, next) = await _kit.SellAsync(customer, [SaleLine(product, 1)]);
        Assert.Equal(NumberOf(first.Number) + 1, NumberOf(next.Number));
    }

    [Fact]
    public async Task A_sale_cannot_take_goods_that_arrived_after_its_date()
    {
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 1m)]);

        var backdated = await _kit.DraftSaleAsync(await _kit.CustomerAsync(), [SaleLine(product, 1)], date: Today.AddDays(-1));

        Assert.Equal(TradeErrors.InsufficientStock, await CodeOf(_kit.PostSaleAsync(backdated)));
    }

    [Fact]
    public async Task Someone_who_is_both_customer_and_supplier_nets_in_one_balance()
    {
        var (product, _) = await _kit.ProductAsync(salePrice: 2m);
        var both = await _kit.CounterpartyAsync(isCustomer: true, isSupplier: true);
        await _kit.ReceiveAsync(both, [ReceiptLine(product, 250, 2m)]); // we owe them 500
        Assert.Equal(-500m, await _kit.BalanceAsync(both));

        var (sale, posted) = await _kit.SellAsync(both, [SaleLine(product, 100)]); // they buy 200 back
        Assert.Equal(-300m, posted.BalanceAfter);

        // Not an advance for them: we still owe them, so the cancellation goes through
        Assert.Equal("OK", await CodeOf(_kit.CancelSaleAsync(sale, posted.Version)));
        Assert.Equal(-500m, await _kit.BalanceAsync(both));
    }

    [Fact]
    public async Task A_sale_at_price_zero_posts_and_cancels_with_its_stock_back()
    {
        // A free sample: the sale writes no customer row, only its stock
        var (product, _) = await _kit.ProductAsync(salePrice: 0m);
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 1m)]);
        var customer = await _kit.CustomerAsync();

        var (sale, posted) = await _kit.SellAsync(customer, [SaleLine(product, 2)]);
        Assert.Equal(0m, posted.BalanceAfter);
        Assert.Empty(await _kit.EntriesAsync(customer));
        Assert.Equal(3m, await _kit.OnHandAsync(product));

        Assert.Equal("OK", await CodeOf(_kit.CancelSaleAsync(sale, posted.Version)));
        Assert.Equal(5m, await _kit.OnHandAsync(product));
        Assert.Equal(0m, await _kit.BalanceAsync(customer));
    }

    [Fact]
    public async Task What_was_deactivated_is_not_sold_to_or_paid_into()
    {
        var cash = await _kit.AccountAsync();
        var customer = await _kit.CustomerAsync();
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 2m)]);
        var draft = await _kit.DraftSaleAsync(customer, [SaleLine(product, 1)], [Payment(cash, 2.10m)]);

        await _kit.ChangeAsync<MoneyAccount>(cash, a => a.Deactivate());
        Assert.Equal(TradeErrors.InactiveAccount, await CodeOf(_kit.PostSaleAsync(draft)));

        await _kit.ChangeAsync<Product>(product, p => p.SetActive(false));
        var unpaid = await _kit.DraftSaleAsync(customer, [SaleLine(product, 1)]);
        Assert.Equal(TradeErrors.InactiveProduct, await CodeOf(_kit.PostSaleAsync(unpaid)));

        await _kit.ChangeAsync<Counterparty>(customer, c => c.SetActive(false));
        Assert.Equal(TradeErrors.InactiveCounterparty, await CodeOf(_kit.PostSaleAsync(unpaid)));
        Assert.Equal(5m, await _kit.OnHandAsync(product));
    }
}
