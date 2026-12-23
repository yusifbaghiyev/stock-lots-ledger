namespace StockLedger.Domain;

/// <summary>
/// A wholesale sale to a customer: goods leave their lots at lot cost, the customer owes the total, every
/// payment brings money in and settles that much. What is not paid is the customer's debt. There is no
/// separate "on credit" step.
/// </summary>
public class Sale : TradeDocument
{
    public override DocumentType Type => DocumentType.Sale;

    public Guid? CustomerId { get; private set; }
    public decimal Total { get; private set; }
    public decimal PaidTotal { get; private set; }

    // Known after posting: the cost of the lots the sale took from
    public decimal CostTotal { get; private set; }

    // The customer's balance right before and after the posting, kept for the printed invoice
    public decimal? BalanceBefore { get; private set; }
    public decimal? BalanceAfter { get; private set; }

    private readonly List<SaleLine> _lines = [];
    public IReadOnlyCollection<SaleLine> Lines => _lines.AsReadOnly();

    private readonly List<SalePayment> _payments = [];
    public IReadOnlyCollection<SalePayment> Payments => _payments.AsReadOnly();

    private Sale() { }

    public static Sale CreateDraft(SaleDraft draft)
    {
        var sale = new Sale { CustomerId = draft.CustomerId };
        sale.Init(draft.DocumentDate);

        var lineNo = 1;
        foreach (var line in draft.Lines)
            sale._lines.Add(new SaleLine(sale.Id, lineNo++, line));
        foreach (var payment in draft.Payments)
            sale._payments.Add(new SalePayment(sale.Id, payment.AccountId, payment.Amount));

        sale.Total = sale._lines.Sum(l => l.LineTotal);
        sale.PaidTotal = sale._payments.Sum(p => p.Amount);
        return sale;
    }

    public void RecordCost(Guid lineId, decimal costAmount)
    {
        _lines.Single(l => l.Id == lineId).RecordCost(costAmount);
        CostTotal = _lines.Sum(l => l.CostAmount);
    }

    public void RecordBalances(decimal before, decimal after)
    {
        EnsureDraft();
        BalanceBefore = before;
        BalanceAfter = after;
    }
}

public sealed record SaleDraft(DateOnly DocumentDate, Guid? CustomerId, IReadOnlyList<SaleLineDraft> Lines, IReadOnlyList<PaymentDraft> Payments);

// QuantityBase and ListPrice are computed by the caller from the product and its packaging
public sealed record SaleLineDraft(
    Guid ProductId, Guid? PackagingId, decimal Quantity, decimal QuantityBase, decimal ListPrice, decimal UnitPrice);

public class SaleLine : Entity
{
    public Guid SaleId { get; private set; }
    public int LineNo { get; private set; }
    public Guid ProductId { get; private set; }
    public Guid? PackagingId { get; private set; }

    // As typed (in the packaging, or the base unit)
    public decimal Quantity { get; private set; }
    public decimal QuantityBase { get; private set; }

    // The product's price for one typed unit when the line was written (sale price x factor)
    public decimal ListPrice { get; private set; }

    // The price charged for one typed unit, 2 decimals
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal { get; private set; }
    public decimal CostAmount { get; private set; }

    public bool PriceChanged => UnitPrice != ListPrice;

    private SaleLine() { }

    internal SaleLine(Guid saleId, int lineNo, SaleLineDraft draft)
    {
        if (draft.Quantity <= 0 || draft.QuantityBase <= 0)
            throw new DomainException("A line needs a positive quantity.", TradeErrors.QuantityPrecision);
        if (draft.UnitPrice < 0 || !Money.HasAtMostDecimals(draft.UnitPrice, Money.AmountDecimals))
            throw new DomainException("The price must be zero or more, in qəpik.", "InvalidPrice");

        SaleId = saleId;
        LineNo = lineNo;
        ProductId = draft.ProductId;
        PackagingId = draft.PackagingId;
        Quantity = draft.Quantity;
        QuantityBase = draft.QuantityBase;
        ListPrice = draft.ListPrice;
        UnitPrice = draft.UnitPrice;
        LineTotal = Money.LineTotal(draft.Quantity, draft.UnitPrice);
    }

    internal void RecordCost(decimal costAmount) => CostAmount = costAmount;
}

public class SalePayment : Entity
{
    public Guid SaleId { get; private set; }
    public Guid AccountId { get; private set; }
    public decimal Amount { get; private set; }

    private SalePayment() { }

    internal SalePayment(Guid saleId, Guid accountId, decimal amount)
    {
        if (amount <= 0 || !Money.HasAtMostDecimals(amount, Money.AmountDecimals))
            throw new DomainException("A payment must be positive, in qəpik.", "InvalidAmount");
        SaleId = saleId;
        AccountId = accountId;
        Amount = amount;
    }
}
