namespace StockLedger.Domain;

/// <summary>
/// Goods received from a supplier (Purchase) or the opening stock (Opening, no supplier, no money).
/// Posting creates one lot per line.
/// </summary>
public class GoodsReceipt : TradeDocument
{
    public override DocumentType Type => DocumentType.GoodsReceipt;

    public ReceiptKind Kind { get; private set; }
    public Guid? SupplierId { get; private set; }
    public decimal Total { get; private set; }
    public decimal PaidTotal { get; private set; }

    private readonly List<GoodsReceiptLine> _lines = [];
    public IReadOnlyCollection<GoodsReceiptLine> Lines => _lines.AsReadOnly();

    private readonly List<GoodsReceiptPayment> _payments = [];
    public IReadOnlyCollection<GoodsReceiptPayment> Payments => _payments.AsReadOnly();

    private GoodsReceipt() { }

    public static GoodsReceipt CreateDraft(ReceiptDraft draft)
    {
        var receipt = new GoodsReceipt { Kind = draft.Kind, SupplierId = draft.SupplierId };
        receipt.Init(draft.DocumentDate);

        var lineNo = 1;
        foreach (var line in draft.Lines)
            receipt._lines.Add(new GoodsReceiptLine(receipt.Id, lineNo++, line));
        foreach (var payment in draft.Payments)
            receipt._payments.Add(new GoodsReceiptPayment(receipt.Id, payment.AccountId, payment.Amount));

        receipt.Total = receipt._lines.Sum(l => l.LineTotal);
        receipt.PaidTotal = receipt._payments.Sum(p => p.Amount);
        return receipt;
    }

    // Links a line to the lot its posting created
    public void AttachLot(Guid lineId, Guid lotId) => _lines.Single(l => l.Id == lineId).AttachLot(lotId);
}

public sealed record ReceiptDraft(
    DateOnly DocumentDate, ReceiptKind Kind, Guid? SupplierId, IReadOnlyList<ReceiptLineDraft> Lines, IReadOnlyList<PaymentDraft> Payments);

// QuantityBase is computed by the caller from the product's packaging
public sealed record ReceiptLineDraft(
    Guid ProductId, Guid? PackagingId, decimal Quantity, decimal QuantityBase, decimal UnitCost, DateOnly? ExpiryDate);

public sealed record PaymentDraft(Guid AccountId, decimal Amount);

public class GoodsReceiptLine : Entity
{
    public Guid ReceiptId { get; private set; }
    public int LineNo { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? PackagingId { get; private set; }

    // As typed (in the packaging, or the base unit)
    public decimal Quantity { get; private set; }
    public decimal QuantityBase { get; private set; }

    // Cost of one typed unit (one box when a packaging was chosen), 4 decimals
    public decimal UnitCost { get; private set; }
    public decimal LineTotal { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }
    public Guid? LotId { get; private set; }

    private GoodsReceiptLine() { }

    internal GoodsReceiptLine(Guid receiptId, int lineNo, ReceiptLineDraft draft)
    {
        if (draft.Quantity <= 0 || draft.QuantityBase <= 0)
            throw new DomainException("A line needs a positive quantity.", TradeErrors.QuantityPrecision);
        if (draft.UnitCost < 0 || !Money.HasAtMostDecimals(draft.UnitCost, Money.UnitCostDecimals))
            throw new DomainException("The cost must be zero or more, with up to 4 decimals.", "InvalidCost");

        ReceiptId = receiptId;
        LineNo = lineNo;
        ProductId = draft.ProductId;
        PackagingId = draft.PackagingId;
        Quantity = draft.Quantity;
        QuantityBase = draft.QuantityBase;
        UnitCost = draft.UnitCost;
        LineTotal = Money.LineTotal(draft.Quantity, draft.UnitCost);
        ExpiryDate = draft.ExpiryDate;
    }

    internal void AttachLot(Guid lotId) => LotId = lotId;
}

public class GoodsReceiptPayment : Entity
{
    public Guid ReceiptId { get; private set; }
    public Guid AccountId { get; private set; }
    public decimal Amount { get; private set; }

    private GoodsReceiptPayment() { }

    internal GoodsReceiptPayment(Guid receiptId, Guid accountId, decimal amount)
    {
        if (amount <= 0 || !Money.HasAtMostDecimals(amount, Money.AmountDecimals))
            throw new DomainException("A payment must be positive, in qəpik.", "InvalidAmount");
        ReceiptId = receiptId;
        AccountId = accountId;
        Amount = amount;
    }
}
