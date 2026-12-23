using Npgsql;
using StockLedger.Domain;
using StockLedger.Posting;
using static StockLedger.Tests.TradeKit;

namespace StockLedger.Tests;

// Postings that run at the same moment: numbers stay unique and gapless, two documents cannot take the same
// last units, a double click posts once.
[Collection(DatabaseCollection.Name)]
public class PostingConcurrencyTests(Database database)
{
    private readonly TradeKit _kit = new(database);

    [Fact]
    public async Task Receipts_posted_at_the_same_time_get_distinct_consecutive_numbers()
    {
        var (product, _) = await _kit.ProductAsync();
        var drafts = new List<DraftDto>();
        for (var i = 0; i < 6; i++) drafts.Add(await _kit.DraftReceiptAsync(null, [ReceiptLine(product, 1, 1m)]));

        var posted = await Task.WhenAll(drafts.Select(_kit.PostReceiptAsync));

        Assert.All(posted, result => Assert.True(result.IsSuccess));
        var numbers = posted.Select(result => NumberOf(result.Value!)).Order().ToList();
        Assert.Equal(Enumerable.Range(numbers[0], 6), numbers);
        Assert.Equal(6m, await _kit.OnHandAsync(product));
    }

    [Fact]
    public async Task Two_sales_racing_for_the_last_units_cannot_take_more_than_there_is()
    {
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 1m)]);
        var first = await _kit.DraftSaleAsync(await _kit.CustomerAsync(), [SaleLine(product, 4)]);
        var second = await _kit.DraftSaleAsync(await _kit.CustomerAsync(), [SaleLine(product, 4)]);

        var codes = await Task.WhenAll(CodeOf(_kit.PostSaleAsync(first)), CodeOf(_kit.PostSaleAsync(second)));

        Assert.Equal([TradeErrors.InsufficientStock, "OK"], codes.Order());
        Assert.Equal(1m, Assert.Single(await _kit.LotsAsync(product)).QuantityRemaining);
    }

    /// <summary>
    /// Two sales already queue on their shared number counter. A sale racing something that takes no sale
    /// number (the cancellation of another sale) does not: only the lot lock puts those in a queue. So this
    /// test plays the other side in its own transaction, holding the lot while it empties it.
    /// </summary>
    [Fact]
    public async Task A_sale_waits_for_a_lot_another_transaction_holds_and_then_sees_what_it_left()
    {
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 1m)]);
        var lot = Assert.Single(await _kit.LotsAsync(product));
        var draft = await _kit.DraftSaleAsync(await _kit.CustomerAsync(), [SaleLine(product, 1)]);

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var competitor = await connection.BeginTransactionAsync();
        await using (var take = new NpgsqlCommand("""
            UPDATE trade.lots SET quantity_remaining = 0, cost_remaining = 0 WHERE id = @lot;
            INSERT INTO trade.stock_movements (id, product_id, lot_id, quantity, cost_amount, created_at_utc, updated_at_utc,
                entry_date, entry_kind, document_type, document_id, document_line_id, document_number)
            VALUES (gen_random_uuid(), @product, @lot, -5, -5, now(), now(), @today, 'Posting', 'Sale', gen_random_uuid(), NULL, 'S-TEST');
            """, connection, competitor))
        {
            take.Parameters.AddWithValue("lot", lot.Id);
            take.Parameters.AddWithValue("product", product);
            take.Parameters.AddWithValue("today", Today);
            await take.ExecuteNonQueryAsync();
        }

        var post = CodeOf(_kit.PostSaleAsync(draft));
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.False(post.IsCompleted); // waiting for the lot
        await competitor.CommitAsync();

        // It read the lot only after the other side committed: nothing left to sell
        Assert.Equal(TradeErrors.InsufficientStock, await post);
        Assert.Equal(0m, Assert.Single(await _kit.LotsAsync(product, includeEmpty: true)).QuantityRemaining);
        Assert.Equal(DocumentStatus.Draft, (await _kit.SaleAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task A_double_click_posts_the_sale_once_and_the_second_click_is_told_to_reload()
    {
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 6, 1m)]);
        var customer = await _kit.CustomerAsync();
        var draft = await _kit.DraftSaleAsync(customer, [SaleLine(product, 3)]);

        // Both clicks carry the same version, as the same screen sends them
        var codes = await Task.WhenAll(CodeOf(_kit.PostSaleAsync(draft)), CodeOf(_kit.PostSaleAsync(draft)));

        // The second waits on the draft's own row and then sees it was posted. There was stock for both
        Assert.Equal([TradeErrors.ConcurrentChange, "OK"], codes.Order());
        Assert.Equal(3m, await _kit.OnHandAsync(product));
        Assert.Equal(3 * 2.10m, await _kit.BalanceAsync(customer));
        Assert.Equal(DocumentStatus.Posted, (await _kit.SaleAsync(draft.Id)).Status);
    }

    [Fact]
    public async Task A_double_click_on_cancel_cancels_once()
    {
        var cash = await _kit.AccountAsync();
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 3, 1m)]);
        var customer = await _kit.CustomerAsync();
        var (sale, posted) = await _kit.SellAsync(customer, [SaleLine(product, 3)], [Payment(cash, 5m)]);

        var codes = await Task.WhenAll(
            CodeOf(_kit.CancelSaleAsync(sale, posted.Version)), CodeOf(_kit.CancelSaleAsync(sale, posted.Version)));

        Assert.Equal([TradeErrors.ConcurrentChange, "OK"], codes.Order());
        Assert.Equal(3m, await _kit.OnHandAsync(product));
        Assert.Equal(0m, await _kit.BalanceAsync(customer));
        Assert.Equal(0m, await _kit.CashAsync(cash));
    }
}
