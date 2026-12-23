using StockLedger.Domain;

namespace StockLedger.Posting;

/// <summary>
/// The ledger rows of one posting or one reversal, collected first and written together by LedgerWriter.
/// A stock row changes its lot's cached remaining at the same time, so a lot never differs from its
/// movements, even within the transaction.
/// </summary>
public sealed class LedgerBatch(LedgerContext context)
{
    public LedgerContext Context { get; } = context;

    internal List<StockMovement> Movements { get; } = [];
    internal List<CounterpartyEntry> CounterpartyEntries { get; } = [];
    internal List<MoneyEntry> MoneyEntries { get; } = [];
    internal SortedDictionary<Guid, decimal> CounterpartyDeltas { get; } = [];
    internal SortedDictionary<Guid, decimal> AccountDeltas { get; } = [];

    // Quantity in base units and cost, both signed: + in, − out
    public void Stock(Guid? lineId, Lot lot, decimal quantity, decimal costAmount)
    {
        lot.Apply(quantity, costAmount);
        Movements.Add(StockMovement.Create(Context, lineId, lot.ProductId, lot.Id, quantity, costAmount));
    }

    // + the counterparty owes us more, − less (or we owe it more)
    public void Counterparty(Guid? lineId, Guid counterpartyId, decimal amount)
    {
        if (amount == 0) return;
        CounterpartyEntries.Add(CounterpartyEntry.Create(Context, lineId, counterpartyId, amount));
        CounterpartyDeltas[counterpartyId] = CounterpartyDeltas.GetValueOrDefault(counterpartyId) + amount;
    }

    // + money in, − money out
    public void Money(Guid? lineId, Guid accountId, decimal amount)
    {
        if (amount == 0) return;
        MoneyEntries.Add(MoneyEntry.Create(Context, lineId, accountId, amount));
        AccountDeltas[accountId] = AccountDeltas.GetValueOrDefault(accountId) + amount;
    }
}

// The balances right after the batch was written, for the rules that depend on them
public sealed record LedgerResult(IReadOnlyDictionary<Guid, decimal> CounterpartyBalances, IReadOnlyDictionary<Guid, decimal> AccountBalances);

/// <summary>
/// Writes a LedgerBatch: inserts its rows and applies the cached balance deltas in the lock order
/// (counterparties by id, then accounts by id). The caller has already taken the document number and locked
/// the lots. Must run inside the posting transaction.
/// </summary>
public sealed class LedgerWriter(ITradeUnitOfWork unitOfWork, ITradeLedger ledger)
{
    public async Task<LedgerResult> WriteAsync(LedgerBatch batch, CancellationToken ct)
    {
        unitOfWork.StockMovements.AddRange(batch.Movements);
        unitOfWork.CounterpartyEntries.AddRange(batch.CounterpartyEntries);
        unitOfWork.MoneyEntries.AddRange(batch.MoneyEntries);

        var counterparties = new Dictionary<Guid, decimal>();
        foreach (var (id, delta) in batch.CounterpartyDeltas)
        {
            if (delta == 0) continue;
            counterparties[id] = await ledger.AddToCounterpartyBalanceAsync(id, delta, ct);
        }

        var accounts = new Dictionary<Guid, decimal>();
        foreach (var (id, delta) in batch.AccountDeltas)
        {
            if (delta == 0) continue;
            accounts[id] = await ledger.AddToAccountBalanceAsync(id, delta, ct);
        }

        return new LedgerResult(counterparties, accounts);
    }
}
