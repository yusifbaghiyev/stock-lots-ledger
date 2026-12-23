using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StockLedger.Domain;
using StockLedger.Persistence.Configurations;
using StockLedger.Posting;

namespace StockLedger.Persistence;

/// <summary>
/// Single locking statements, run on the context's connection inside its open transaction. Each row they
/// touch stays locked until the transaction ends, which is what puts two postings in a queue when they
/// compete for the same lot, counter, counterparty or account.
/// </summary>
public sealed class TradeLedger(TradeDbContext context) : ITradeLedger
{
    // QB: "qəbul", a goods receipt. S: "satış", a sale
    private static readonly IReadOnlyDictionary<DocumentType, string> Prefixes = new Dictionary<DocumentType, string>
    {
        [DocumentType.GoodsReceipt] = "QB",
        [DocumentType.Sale] = "S",
    };

    public async Task<IReadOnlyList<Lot>> LockAvailableLotsAsync(IReadOnlyCollection<Guid> productIds, DateOnly onOrBefore, CancellationToken ct)
    {
        EnsureTransaction();
        var ids = productIds.ToArray();
        // Tracked on purpose: the posting changes their remaining quantity and cost
        return await context.Lots
            .FromSql($"""
                SELECT * FROM trade.lots
                WHERE product_id = ANY({ids}) AND quantity_remaining > 0 AND received_date <= {onOrBefore}
                ORDER BY id FOR UPDATE
                """)
            .ToListAsync(ct);
    }

    public async Task<Guid?> LockDocumentAsync(DocumentType type, Guid id, CancellationToken ct)
    {
        var table = type switch
        {
            DocumentType.Sale => "sales",
            DocumentType.GoodsReceipt => "goods_receipts",
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a document type."),
        };
        return await ScalarAsync<Guid?>($"SELECT access_stamp FROM trade.{table} WHERE id = @id FOR UPDATE", ct, ("id", id));
    }

    public async Task<IReadOnlyList<Lot>> LockLotsAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken ct)
    {
        EnsureTransaction();
        var ids = lotIds.ToArray();
        return await context.Lots
            .FromSql($"SELECT * FROM trade.lots WHERE id = ANY({ids}) ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
    }

    public async Task<string> NextNumberAsync(DocumentType type, CancellationToken ct)
    {
        // Upsert-and-increment in one statement: the counter row stays locked until commit, so numbers are
        // gapless (a rolled-back posting gives its number back).
        var next = await ScalarAsync<long>(
            """
            INSERT INTO trade.document_counters (document_type, last_number) VALUES (@type, 1)
            ON CONFLICT (document_type) DO UPDATE SET last_number = trade.document_counters.last_number + 1
            RETURNING last_number
            """,
            ct, ("type", type.ToString()));
        return string.Create(CultureInfo.InvariantCulture, $"{Prefixes[type]}-{next:000000}");
    }

    public async Task<decimal> LockCounterpartyBalanceAsync(Guid counterpartyId, CancellationToken ct)
    {
        var balance = await ScalarAsync<decimal?>("SELECT balance FROM trade.counterparties WHERE id = @id FOR UPDATE", ct, ("id", counterpartyId));
        return balance ?? throw new DomainException("Not found", TradeErrors.CounterpartyNotFound);
    }

    public Task<decimal> AddToCounterpartyBalanceAsync(Guid counterpartyId, decimal delta, CancellationToken ct) =>
        UpdateBalanceAsync("UPDATE trade.counterparties SET balance = balance + @delta WHERE id = @id RETURNING balance",
            counterpartyId, delta, TradeErrors.CounterpartyNotFound, ct);

    public async Task<decimal> AddToAccountBalanceAsync(Guid accountId, decimal delta, CancellationToken ct)
    {
        try
        {
            return await UpdateBalanceAsync("UPDATE trade.money_accounts SET balance = balance + @delta WHERE id = @id RETURNING balance",
                accountId, delta, TradeErrors.AccountNotFound, ct);
        }
        catch (Exception ex) when (PostgresErrors.IsCheckViolation(ex, MoneyAccountConfiguration.BalanceCheck))
        {
            throw new DomainException("There is not enough money in the account.", TradeErrors.InsufficientFunds);
        }
    }

    private async Task<decimal> UpdateBalanceAsync(string sql, Guid id, decimal delta, string notFoundCode, CancellationToken ct)
    {
        var result = await ScalarAsync<decimal?>(sql, ct, ("delta", delta), ("id", id));
        return result ?? throw new DomainException("Not found", notFoundCode);
    }

    private async Task<T> ScalarAsync<T>(string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        var transaction = EnsureTransaction();
        var connection = context.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        var result = await command.ExecuteScalarAsync(ct);
        return result is null or DBNull ? default! : (T)Convert.ChangeType(result, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), CultureInfo.InvariantCulture);
    }

    private DbTransaction EnsureTransaction() =>
        context.Database.CurrentTransaction?.GetDbTransaction()
        ?? throw new InvalidOperationException("Ledger statements must run inside the posting transaction.");
}
