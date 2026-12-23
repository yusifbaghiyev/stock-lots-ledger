namespace StockLedger.Domain;

/// <summary>
/// What every document shares: number, business date and the Draft -> Posted -> Reversed lifecycle.
/// A posted document never changes again except to become Reversed. Its ledger rows are written by the
/// posting code, not by this class.
/// </summary>
public abstract class TradeDocument : Entity
{
    public const int ReasonMaxLength = 300;

    public abstract DocumentType Type { get; }

    public string? Number { get; private set; }
    public DateOnly DocumentDate { get; protected set; }
    public DocumentStatus Status { get; private set; }
    public DateTime? PostedAtUtc { get; private set; }
    public DateTime? ReversedAtUtc { get; private set; }
    public string? ReversalReason { get; private set; }

    // Concurrency token, sent to the client as the version: every change gives it a new value
    public Guid AccessStamp { get; private set; }

    protected TradeDocument() { }

    protected void Init(DateOnly documentDate)
    {
        Status = DocumentStatus.Draft;
        DocumentDate = documentDate;
        AccessStamp = Guid.NewGuid();
    }

    public void EnsureDraft()
    {
        if (Status != DocumentStatus.Draft)
            throw new DomainException("Only a draft can be changed.", TradeErrors.DocumentNotDraft);
    }

    public void EnsurePosted()
    {
        if (Status != DocumentStatus.Posted)
            throw new DomainException("Only a posted document can be cancelled.", TradeErrors.DocumentNotPosted);
    }

    // Called once all ledger rows are in place, in the same transaction
    public void MarkPosted(string number, DateTime nowUtc)
    {
        EnsureDraft();
        Number = number;
        Status = DocumentStatus.Posted;
        PostedAtUtc = nowUtc;
        Touch();
    }

    // Called once the mirror rows are in place, in the same transaction
    public void MarkReversed(string reason, DateTime nowUtc)
    {
        EnsurePosted();
        if (string.IsNullOrWhiteSpace(reason))
            throw new DomainException("A cancellation needs a reason.", TradeErrors.ReasonRequired);
        if (reason.Trim().Length > ReasonMaxLength)
            throw new DomainException($"The reason is at most {ReasonMaxLength} characters.", "ReasonTooLong");

        Status = DocumentStatus.Reversed;
        ReversedAtUtc = nowUtc;
        ReversalReason = reason.Trim();
        Touch();
    }

    protected void Touch()
    {
        AccessStamp = Guid.NewGuid();
        UpdateTimestamp();
    }
}
