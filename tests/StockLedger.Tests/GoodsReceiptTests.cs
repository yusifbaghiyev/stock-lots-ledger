using StockLedger.Domain;
using static StockLedger.Tests.TradeKit;

namespace StockLedger.Tests;

[Collection(DatabaseCollection.Name)]
public class GoodsReceiptTests(Database database)
{
    private readonly TradeKit _kit = new(database);

    [Fact]
    public async Task A_purchase_creates_a_lot_per_line_and_moves_the_debt_and_the_money()
    {
        var cash = await _kit.AccountAsync(holding: 500m);
        var (tea, box) = await _kit.ProductAsync(tracksExpiry: true, packaging: "qutu", factor: 12);
        var supplier = await _kit.SupplierAsync();

        // 10 boxes x 18.00 (1 box = 12), expiry 2027-03-01, 100 paid in cash
        var receipt = await _kit.ReceiveAsync(supplier,
            [ReceiptLine(tea, 10, 18.00m, box, new DateOnly(2027, 3, 1))],
            [Payment(cash, 100m)]);

        Assert.Matches(@"^QB-\d{6}$", receipt.Number);
        var saved = await _kit.ReceiptAsync(receipt.Id);
        Assert.Equal((DocumentStatus.Posted, 180.00m, 100.00m), (saved.Status, saved.Total, saved.PaidTotal));
        var line = Assert.Single(saved.Lines);
        Assert.Equal((120m, 180.00m), (line.QuantityBase, line.LineTotal));

        var lot = Assert.Single(await _kit.LotsAsync(tea));
        Assert.Equal(line.LotId, lot.Id);
        Assert.Equal((120m, 120m, 1.5000m, 180.00m), (lot.QuantityReceived, lot.QuantityRemaining, lot.UnitCost, lot.CostRemaining));
        Assert.Equal(new DateOnly(2027, 3, 1), lot.ExpiryDate);
        var movement = Assert.Single(await _kit.MovementsAsync(tea));
        Assert.Equal((EntryKind.Posting, 120m, 180.00m, receipt.Number), (movement.EntryKind, movement.Quantity, movement.CostAmount, movement.DocumentNumber));

        // We owe the supplier 80, the cash box paid 100
        Assert.Equal(-80.00m, await _kit.BalanceAsync(supplier));
        Assert.Equal(400m, await _kit.CashAsync(cash));
        Assert.Equal([-180.00m, 100.00m], (await _kit.EntriesAsync(supplier)).Select(e => e.Amount).Order());
    }

    [Fact]
    public async Task Opening_stock_adds_lots_without_a_supplier_or_money()
    {
        var (flour, _) = await _kit.ProductAsync(unit: database.Kilos);

        await _kit.ReceiveAsync(null, [ReceiptLine(flour, 12.5m, 3.20m)]);

        var lot = Assert.Single(await _kit.LotsAsync(flour));
        Assert.Equal((12.5m, 40.00m), (lot.QuantityRemaining, lot.CostRemaining));

        // Opening stock with a supplier is a purchase in disguise
        var supplier = await _kit.SupplierAsync();
        var disguised = await _kit.DraftReceiptAsync(supplier, [ReceiptLine(flour, 1, 1m)], kind: ReceiptKind.Opening);
        Assert.Equal(TradeErrors.SupplierNotAllowed, await CodeOf(_kit.PostReceiptAsync(disguised)));
    }

    [Fact]
    public async Task A_purchase_needs_a_supplier_and_an_expiry_tracked_product_needs_a_date()
    {
        var (plain, _) = await _kit.ProductAsync();
        var (perishable, _) = await _kit.ProductAsync(tracksExpiry: true);

        var noSupplier = await _kit.DraftReceiptAsync(null, [ReceiptLine(plain, 1, 1m)], kind: ReceiptKind.Purchase);
        Assert.Equal(TradeErrors.SupplierRequired, await CodeOf(_kit.PostReceiptAsync(noSupplier)));

        var noExpiry = await _kit.DraftReceiptAsync(null, [ReceiptLine(perishable, 1, 1m)]);
        Assert.Equal(TradeErrors.ExpiryDateRequired, await CodeOf(_kit.PostReceiptAsync(noExpiry)));

        var notSupplier = await _kit.DraftReceiptAsync(await _kit.CustomerAsync(), [ReceiptLine(plain, 1, 1m)]);
        Assert.Equal(TradeErrors.NotASupplier, await CodeOf(_kit.PostReceiptAsync(notSupplier)));

        var future = await _kit.DraftReceiptAsync(null, [ReceiptLine(plain, 1, 1m)], date: Today.AddDays(1));
        Assert.Equal(TradeErrors.FutureDate, await CodeOf(_kit.PostReceiptAsync(future)));

        var empty = await _kit.DraftReceiptAsync(null, []);
        Assert.Equal(TradeErrors.DocumentEmpty, await CodeOf(_kit.PostReceiptAsync(empty)));

        Assert.Empty(await _kit.LotsAsync(plain));
    }

    [Fact]
    public async Task Quantities_must_fit_the_unit()
    {
        var (pieces, _) = await _kit.ProductAsync();

        var error = await Assert.ThrowsAsync<DomainException>(() => _kit.DraftReceiptAsync(null, [ReceiptLine(pieces, 1.5m, 1m)]));

        Assert.Equal(TradeErrors.QuantityPrecision, error.Code);
    }

    [Fact]
    public async Task A_refused_receipt_changes_nothing_and_gives_its_number_back()
    {
        var cash = await _kit.AccountAsync(holding: 100m);
        var supplier = await _kit.SupplierAsync();
        var (product, _) = await _kit.ProductAsync();
        var first = await _kit.ReceiveAsync(supplier, [ReceiptLine(product, 1, 10m)]);

        // 50 bought, 70 paid while we owed 10: the supplier would owe us 10. Refused, all of it
        var overpaid = await _kit.DraftReceiptAsync(supplier, [ReceiptLine(product, 5, 10m)], [Payment(cash, 70m)]);
        Assert.Equal(TradeErrors.OverpaymentNotAllowed, await CodeOf(_kit.PostReceiptAsync(overpaid)));

        Assert.Equal(DocumentStatus.Draft, (await _kit.ReceiptAsync(overpaid.Id)).Status);
        Assert.Equal(1m, await _kit.OnHandAsync(product));
        Assert.Equal(-10.00m, await _kit.BalanceAsync(supplier));
        Assert.Equal(100m, await _kit.CashAsync(cash));

        // The refused posting's number went back: the next one follows the first without a gap
        var next = await _kit.ReceiveAsync(supplier, [ReceiptLine(product, 1, 10m)]);
        Assert.Equal(NumberOf(first.Number) + 1, NumberOf(next.Number));
    }

    [Fact]
    public async Task Paying_more_than_the_account_holds_is_refused()
    {
        var cash = await _kit.AccountAsync(holding: 20m);
        var supplier = await _kit.SupplierAsync();
        var (product, _) = await _kit.ProductAsync();

        var receipt = await _kit.DraftReceiptAsync(supplier, [ReceiptLine(product, 1, 30m)], [Payment(cash, 25m)]);
        Assert.Equal(TradeErrors.InsufficientFunds, await CodeOf(_kit.PostReceiptAsync(receipt)));

        Assert.Equal(20m, await _kit.CashAsync(cash));
        Assert.Equal(0m, await _kit.BalanceAsync(supplier));
        Assert.Empty(await _kit.LotsAsync(product));
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_a_posted_receipt_is_not_posted_again()
    {
        var (product, _) = await _kit.ProductAsync();
        var draft = await _kit.DraftReceiptAsync(null, [ReceiptLine(product, 2, 1m)]);

        Assert.Equal(TradeErrors.ConcurrentChange, await CodeOf(_kit.PostReceiptAsync(draft with { Version = Guid.NewGuid() })));
        Assert.Equal(TradeErrors.DocumentNotFound, await CodeOf(_kit.PostReceiptAsync(draft with { Id = Guid.NewGuid() })));
        Assert.Equal("OK", await CodeOf(_kit.PostReceiptAsync(draft)));

        // The version the draft had is gone, and with the new one it is no longer a draft
        Assert.Equal(TradeErrors.ConcurrentChange, await CodeOf(_kit.PostReceiptAsync(draft)));
        var posted = await _kit.ReceiptAsync(draft.Id);
        Assert.Equal(TradeErrors.DocumentNotDraft, await CodeOf(_kit.PostReceiptAsync(draft with { Version = posted.AccessStamp })));
        Assert.Equal(2m, await _kit.OnHandAsync(product));
    }
}
