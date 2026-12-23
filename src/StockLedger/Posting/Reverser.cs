using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;

namespace StockLedger.Posting;

/// <summary>
/// Cancels a posted document the one way the model allows: for every ledger row the posting wrote, a mirror
/// row with the opposite sign, kind Reversal, dated today. Stock goes back to the same lots at the same
/// cost, balances return to what they were. Nothing is deleted.
/// </summary>
public sealed class Reverser(ITradeUnitOfWork unitOfWork, ITradeLedger ledger, LedgerWriter writer)
{
    // Returns the balances right after the mirror rows
    public async Task<LedgerResult> ReverseAsync(TradeDocument document, DateOnly reversalDate, CancellationToken ct)
    {
        var type = document.Type;
        var id = document.Id;

        var movements = await unitOfWork.StockMovements.AsNoTracking()
            .Where(m => m.DocumentType == type && m.DocumentId == id && m.EntryKind == EntryKind.Posting)
            .OrderBy(m => m.Id).ToListAsync(ct);
        var counterpartyEntries = await unitOfWork.CounterpartyEntries.AsNoTracking()
            .Where(e => e.DocumentType == type && e.DocumentId == id && e.EntryKind == EntryKind.Posting)
            .OrderBy(e => e.Id).ToListAsync(ct);
        var moneyEntries = await unitOfWork.MoneyEntries.AsNoTracking()
            .Where(e => e.DocumentType == type && e.DocumentId == id && e.EntryKind == EntryKind.Posting)
            .OrderBy(e => e.Id).ToListAsync(ct);

        var lotIds = movements.Select(m => m.LotId).Distinct().ToList();
        var lots = (await ledger.LockLotsAsync(lotIds, ct)).ToDictionary(l => l.Id);

        var batch = new LedgerBatch(new LedgerContext(type, id, document.Number!, reversalDate, EntryKind.Reversal));
        foreach (var m in movements)
            batch.Stock(m.DocumentLineId, lots[m.LotId], -m.Quantity, -m.CostAmount);
        foreach (var e in counterpartyEntries)
            batch.Counterparty(e.DocumentLineId, e.CounterpartyId, -e.Amount);
        foreach (var e in moneyEntries)
            batch.Money(e.DocumentLineId, e.AccountId, -e.Amount);

        return await writer.WriteAsync(batch, ct);
    }
}
