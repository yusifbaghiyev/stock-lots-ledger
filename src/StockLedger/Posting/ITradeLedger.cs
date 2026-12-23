using StockLedger.Domain;

namespace StockLedger.Posting;

/// <summary>
/// The SQL-level steps of posting, all inside the caller's open transaction. Each one is a single locking
/// statement that EF's change tracker cannot express.
///
/// Lock order, the same everywhere, so two postings never deadlock: the document's own row, then the
/// document counter, then lots (by id, one statement), then counterparties by id, then money accounts by id.
/// Posting code takes the number first. LedgerWriter keeps the rest of the order.
/// </summary>
public interface ITradeLedger
{
    // A document's own row, locked until commit, and its version (null: no such document). Posting a draft
    // and cancelling a posted document take it before anything else, so a second post or cancel waits.
    Task<Guid?> LockDocumentAsync(DocumentType type, Guid id, CancellationToken ct);

    // The products' lots that still hold stock and had arrived by the given date, row-locked (FOR UPDATE)
    // and tracked, so two postings cannot sell the same units.
    Task<IReadOnlyList<Lot>> LockAvailableLotsAsync(IReadOnlyCollection<Guid> productIds, DateOnly onOrBefore, CancellationToken ct);

    // Specific lots, row-locked and tracked (a reversal puts goods back into them)
    Task<IReadOnlyList<Lot>> LockLotsAsync(IReadOnlyCollection<Guid> lotIds, CancellationToken ct);

    // The next gapless number of the type ("QB-000123"). The counter row stays locked until commit
    Task<string> NextNumberAsync(DocumentType type, CancellationToken ct);

    // The counterparty's balance, row-locked until commit: the debt a sale's invoice shows before it
    Task<decimal> LockCounterpartyBalanceAsync(Guid counterpartyId, CancellationToken ct);

    // balance += delta in one statement, the row stays locked until commit. Returns the new balance
    Task<decimal> AddToCounterpartyBalanceAsync(Guid counterpartyId, decimal delta, CancellationToken ct);

    // The same for a money account. A balance that would go below zero is refused with InsufficientFunds
    Task<decimal> AddToAccountBalanceAsync(Guid accountId, decimal delta, CancellationToken ct);
}
