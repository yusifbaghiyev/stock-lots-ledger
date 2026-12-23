using StockLedger.Domain;
using static StockLedger.Tests.TradeKit;

namespace StockLedger.Tests;

[Collection(DatabaseCollection.Name)]
public class ReversalTests(Database database)
{
    private readonly TradeKit _kit = new(database);

    // 120 pieces at 1.5000 that expire later and 60 at 1.6000 that expire sooner, sold at 2.10
    private async Task<Guid> TeaAsync()
    {
        var (tea, _) = await _kit.ProductAsync(salePrice: 2.10m, tracksExpiry: true);
        await _kit.ReceiveAsync(null, [ReceiptLine(tea, 120, 1.50m, expiry: new DateOnly(2027, 3, 1))], date: Today.AddDays(-2));
        await _kit.ReceiveAsync(null, [ReceiptLine(tea, 60, 1.60m, expiry: new DateOnly(2027, 1, 15))], date: Today.AddDays(-2));
        return tea;
    }

    [Fact]
    public async Task Cancelling_a_sale_returns_everything_and_keeps_the_history()
    {
        var cash = await _kit.AccountAsync();
        var tea = await TeaAsync();
        var customer = await _kit.CustomerAsync();
        var before = (await _kit.LotsAsync(tea)).Select(l => (l.Id, l.QuantityRemaining, l.CostRemaining)).ToList();
        var yesterday = Today.AddDays(-1);
        var (id, posted) = await _kit.SellAsync(customer, [SaleLine(tea, 70)], [Payment(cash, 100m)], date: yesterday);

        Assert.Equal("OK", await CodeOf(_kit.CancelSaleAsync(id, posted.Version, "Wrong customer")));

        var sale = await _kit.SaleAsync(id);
        Assert.Equal((DocumentStatus.Reversed, "Wrong customer"), (sale.Status, sale.ReversalReason));
        Assert.Equal(before, (await _kit.LotsAsync(tea)).Select(l => (l.Id, l.QuantityRemaining, l.CostRemaining)));
        Assert.Equal(0m, await _kit.BalanceAsync(customer));
        Assert.Equal(0m, await _kit.CashAsync(cash));

        // The posting and its mirror stay, under the same number. The mirror is dated on the day of the cancellation
        var movements = (await _kit.MovementsAsync(tea)).Where(m => m.DocumentId == id).ToList();
        Assert.Equal([(EntryKind.Posting, -60m, -96.00m), (EntryKind.Posting, -10m, -15.00m), (EntryKind.Reversal, 10m, 15.00m), (EntryKind.Reversal, 60m, 96.00m)],
            movements.Select(m => (m.EntryKind, m.Quantity, m.CostAmount)).Order());
        Assert.All(movements, m => Assert.Equal(posted.Number, m.DocumentNumber));
        Assert.All(movements, m => Assert.Equal(m.EntryKind == EntryKind.Posting ? yesterday : Today, m.EntryDate));
        Assert.Equal([-147.00m, -100.00m, 100.00m, 147.00m], (await _kit.EntriesAsync(customer)).Select(e => e.Amount).Order());
    }

    [Fact]
    public async Task Cancelling_a_sale_settled_by_a_later_payment_needs_that_payment_cancelled_first()
    {
        var cash = await _kit.AccountAsync();
        var tea = await TeaAsync();
        var customer = await _kit.CustomerAsync();
        var (first, firstPosted) = await _kit.SellAsync(customer, [SaleLine(tea, 70)], [Payment(cash, 100m)]);

        // The second sale is 21.00 and brings 68.00: it also pays the 47.00 left from the first
        var (second, secondPosted) = await _kit.SellAsync(customer, [SaleLine(tea, 10)], [Payment(cash, 68m)]);
        Assert.Equal(0m, await _kit.BalanceAsync(customer));

        // Cancelling the first alone would leave -47.00, an advance
        Assert.Equal(TradeErrors.CancelCreatesAdvance, await CodeOf(_kit.CancelSaleAsync(first, firstPosted.Version)));
        Assert.Equal(DocumentStatus.Posted, (await _kit.SaleAsync(first)).Status);
        Assert.Equal(100m, await _kit.OnHandAsync(tea));

        Assert.Equal("OK", await CodeOf(_kit.CancelSaleAsync(second, secondPosted.Version)));
        Assert.Equal(47m, await _kit.BalanceAsync(customer));
        Assert.Equal("OK", await CodeOf(_kit.CancelSaleAsync(first, firstPosted.Version)));

        Assert.Equal(0m, await _kit.BalanceAsync(customer));
        Assert.Equal(0m, await _kit.CashAsync(cash));
        Assert.Equal([60m, 120m], (await _kit.LotsAsync(tea)).Select(l => l.QuantityRemaining));
    }

    [Fact]
    public async Task Cancelling_cannot_take_an_account_below_zero()
    {
        var cash = await _kit.AccountAsync();
        var tea = await TeaAsync();
        var customer = await _kit.CustomerAsync();
        var (sale, posted) = await _kit.SellAsync(customer, [SaleLine(tea, 70)], [Payment(cash, 100m)]);

        // 80 of the 100 the sale brought is spent on a purchase
        var (sugar, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(await _kit.SupplierAsync(), [ReceiptLine(sugar, 80, 1m)], [Payment(cash, 80m)]);

        Assert.Equal(TradeErrors.InsufficientFunds, await CodeOf(_kit.CancelSaleAsync(sale, posted.Version)));
        Assert.Equal(20m, await _kit.CashAsync(cash));
        Assert.Equal(47m, await _kit.BalanceAsync(customer));
        Assert.Equal(110m, await _kit.OnHandAsync(tea));
    }

    [Fact]
    public async Task A_cancellation_needs_a_reason_and_the_current_version()
    {
        var tea = await TeaAsync();
        var (sale, posted) = await _kit.SellAsync(await _kit.CustomerAsync(), [SaleLine(tea, 1)]);

        Assert.Equal(TradeErrors.ReasonRequired, await CodeOf(_kit.CancelSaleAsync(sale, posted.Version, reason: " ")));
        Assert.Equal(TradeErrors.ConcurrentChange, await CodeOf(_kit.CancelSaleAsync(sale, Guid.NewGuid())));
        Assert.Equal(TradeErrors.DocumentNotFound, await CodeOf(_kit.CancelSaleAsync(Guid.NewGuid(), posted.Version)));

        Assert.Equal(DocumentStatus.Posted, (await _kit.SaleAsync(sale)).Status);
        Assert.Equal(179m, await _kit.OnHandAsync(tea));
    }

    [Fact]
    public async Task A_draft_and_a_cancelled_sale_are_not_cancelled()
    {
        var tea = await TeaAsync();
        var customer = await _kit.CustomerAsync();
        var draft = await _kit.DraftSaleAsync(customer, [SaleLine(tea, 1)]);
        Assert.Equal(TradeErrors.DocumentNotPosted, await CodeOf(_kit.CancelSaleAsync(draft.Id, draft.Version)));

        var (sale, posted) = await _kit.SellAsync(customer, [SaleLine(tea, 1)]);
        Assert.Equal("OK", await CodeOf(_kit.CancelSaleAsync(sale, posted.Version)));

        var cancelled = await _kit.SaleAsync(sale);
        Assert.Equal(TradeErrors.DocumentNotPosted, await CodeOf(_kit.CancelSaleAsync(sale, cancelled.AccessStamp)));
        Assert.Equal(2, (await _kit.MovementsAsync(tea)).Count(m => m.DocumentId == sale));
    }
}
