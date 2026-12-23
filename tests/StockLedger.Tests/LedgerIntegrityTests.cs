using Npgsql;
using static StockLedger.Tests.TradeKit;

namespace StockLedger.Tests;

// The ledgers are the truth: the database refuses to edit or remove a ledger row, and every cached balance
// equals the sum of its ledger.
[Collection(DatabaseCollection.Name)]
public class LedgerIntegrityTests(Database database)
{
    private readonly TradeKit _kit = new(database);

    [Theory]
    [InlineData("UPDATE trade.stock_movements SET quantity = quantity * 2 WHERE document_id = @id")]
    [InlineData("DELETE FROM trade.stock_movements WHERE document_id = @id")]
    [InlineData("UPDATE trade.counterparty_entries SET amount = 0.01 WHERE document_id = @id")]
    [InlineData("DELETE FROM trade.counterparty_entries WHERE document_id = @id")]
    [InlineData("UPDATE trade.money_entries SET amount = 1000000 WHERE document_id = @id")]
    [InlineData("DELETE FROM trade.money_entries WHERE document_id = @id")]
    [InlineData("TRUNCATE trade.stock_movements CASCADE")]
    [InlineData("TRUNCATE trade.counterparty_entries")]
    [InlineData("TRUNCATE trade.money_entries")]
    public async Task The_database_refuses_to_rewrite_a_ledger(string sql)
    {
        var cash = await _kit.AccountAsync();
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(null, [ReceiptLine(product, 5, 1m)]);
        var (sale, _) = await _kit.SellAsync(await _kit.CustomerAsync(), [SaleLine(product, 2)], [Payment(cash, 3m)]);

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", sale);

        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.RestrictViolation, error.SqlState);
        Assert.Contains("append-only", error.MessageText);
        Assert.Equal(3m, await _kit.OnHandAsync(product));
    }

    [Fact]
    public async Task Every_cached_balance_equals_the_sum_of_its_ledger()
    {
        // Some activity of its own, so the check never runs on an empty database
        var cash = await _kit.AccountAsync(holding: 20m);
        var supplier = await _kit.SupplierAsync();
        var customer = await _kit.CustomerAsync();
        var (product, _) = await _kit.ProductAsync();
        await _kit.ReceiveAsync(supplier, [ReceiptLine(product, 3, 0.3333m)], [Payment(cash, 0.5m)]);
        await _kit.SellAsync(customer, [SaleLine(product, 1)], [Payment(cash, 1m)]);
        var (cancelled, posted) = await _kit.SellAsync(customer, [SaleLine(product, 2)]);
        await _kit.CancelSaleAsync(cancelled, posted.Version);
        await CodeOf(_kit.PostSaleAsync(await _kit.DraftSaleAsync(customer, [SaleLine(product, 9)]))); // refused: must leave no trace

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();

        Assert.Equal(0L, await CountAsync(connection, """
            SELECT count(*) FROM trade.lots l
            LEFT JOIN (SELECT lot_id, sum(quantity) q, sum(cost_amount) c FROM trade.stock_movements GROUP BY lot_id) m ON m.lot_id = l.id
            WHERE l.quantity_remaining <> coalesce(m.q, 0) OR l.cost_remaining <> coalesce(m.c, 0)
            """));
        Assert.Equal(0L, await CountAsync(connection, """
            SELECT count(*) FROM trade.counterparties c
            LEFT JOIN (SELECT counterparty_id, sum(amount) a FROM trade.counterparty_entries GROUP BY counterparty_id) e ON e.counterparty_id = c.id
            WHERE c.balance <> coalesce(e.a, 0)
            """));
        Assert.Equal(0L, await CountAsync(connection, """
            SELECT count(*) FROM trade.money_accounts a
            LEFT JOIN (SELECT account_id, sum(amount) s FROM trade.money_entries GROUP BY account_id) e ON e.account_id = a.id
            WHERE a.balance <> coalesce(e.s, 0)
            """));
        // A lot that is empty holds no cost either: every qəpik of a lot is accounted for
        Assert.Equal(0L, await CountAsync(connection,
            "SELECT count(*) FROM trade.lots WHERE quantity_remaining = 0 AND cost_remaining <> 0"));
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
