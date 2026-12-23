namespace StockLedger.Domain;

/// <summary>
/// A ledger row. Rows are only inserted: a database trigger rejects UPDATE and DELETE. Every balance is a sum
/// of these rows. A reversal is a new row with the opposite sign, kind Reversal, dated on the day of the
/// cancellation.
/// </summary>
public abstract class LedgerEntry : Entity
{
    public DateOnly EntryDate { get; protected set; }
    public EntryKind EntryKind { get; protected set; }
    public DocumentType DocumentType { get; protected set; }
    public Guid DocumentId { get; protected set; }
    public Guid? DocumentLineId { get; protected set; }

    // Copied from the document, for statements and movement lists
    public string DocumentNumber { get; protected set; } = null!;

    protected void Stamp(LedgerContext context, Guid? lineId)
    {
        EntryDate = context.EntryDate;
        EntryKind = context.Kind;
        DocumentType = context.DocumentType;
        DocumentId = context.DocumentId;
        DocumentNumber = context.DocumentNumber;
        DocumentLineId = lineId;
    }
}

// What every row written by one posting or one reversal has in common
public sealed record LedgerContext(DocumentType DocumentType, Guid DocumentId, string DocumentNumber, DateOnly EntryDate, EntryKind Kind);

// A movement of one lot. Quantity in base units (+ in, − out), cost signed the same way
public sealed class StockMovement : LedgerEntry
{
    public Guid ProductId { get; private set; }
    public Guid LotId { get; private set; }
    public decimal Quantity { get; private set; }
    public decimal CostAmount { get; private set; }

    private StockMovement() { }

    public static StockMovement Create(LedgerContext context, Guid? lineId, Guid productId, Guid lotId, decimal quantity, decimal costAmount)
    {
        var movement = new StockMovement { ProductId = productId, LotId = lotId, Quantity = quantity, CostAmount = costAmount };
        movement.Stamp(context, lineId);
        return movement;
    }
}

// + the counterparty owes us more, − it owes us less (or we owe it more)
public sealed class CounterpartyEntry : LedgerEntry
{
    public Guid CounterpartyId { get; private set; }
    public decimal Amount { get; private set; }

    private CounterpartyEntry() { }

    public static CounterpartyEntry Create(LedgerContext context, Guid? lineId, Guid counterpartyId, decimal amount)
    {
        var entry = new CounterpartyEntry { CounterpartyId = counterpartyId, Amount = amount };
        entry.Stamp(context, lineId);
        return entry;
    }
}

// + money in, − money out
public sealed class MoneyEntry : LedgerEntry
{
    public Guid AccountId { get; private set; }
    public decimal Amount { get; private set; }

    private MoneyEntry() { }

    public static MoneyEntry Create(LedgerContext context, Guid? lineId, Guid accountId, decimal amount)
    {
        var entry = new MoneyEntry { AccountId = accountId, Amount = amount };
        entry.Stamp(context, lineId);
        return entry;
    }
}
