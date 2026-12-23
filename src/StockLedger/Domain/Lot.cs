namespace StockLedger.Domain;

/// <summary>
/// One receipt line's worth of a product: the quantity, its real unit cost and its expiry date.
/// QuantityRemaining and CostRemaining are caches of the lot's stock movements, changed only together with
/// a movement row.
///
/// A partial take costs round(quantity × unit cost). The take that empties the lot costs whatever value is
/// left, so the costs of all takes add up to exactly what was paid.
/// </summary>
public class Lot : Entity
{
    public Guid ProductId { get; private set; }
    public Guid ReceiptId { get; private set; }
    public Guid ReceiptLineId { get; private set; }
    public DateOnly ReceivedDate { get; private set; }
    public DateOnly? ExpiryDate { get; private set; }

    // Cost of one base unit, 4 decimals
    public decimal UnitCost { get; private set; }

    public decimal QuantityReceived { get; private set; }
    public decimal QuantityRemaining { get; private set; }
    public decimal CostRemaining { get; private set; }

    private Lot() { }

    public static Lot Receive(
        Guid productId, Guid receiptId, Guid receiptLineId, DateOnly receivedDate, DateOnly? expiryDate, decimal quantityBase, decimal lineTotal)
    {
        if (quantityBase <= 0) throw new DomainException("A lot needs a positive quantity.", TradeErrors.QuantityPrecision);
        return new Lot
        {
            ProductId = productId,
            ReceiptId = receiptId,
            ReceiptLineId = receiptLineId,
            ReceivedDate = receivedDate,
            ExpiryDate = expiryDate,
            UnitCost = Money.RoundUnitCost(lineTotal / quantityBase),
            QuantityReceived = quantityBase,
            // Starts empty: the receipt's own + movement fills it, so the remaining quantity is always
            // exactly the sum of the lot's movements.
            QuantityRemaining = 0,
            CostRemaining = 0,
        };
    }

    // The cost of taking this quantity out now
    public decimal CostOf(decimal quantity)
    {
        if (quantity == QuantityRemaining) return CostRemaining;
        var cost = Money.Round(quantity * UnitCost);
        return Math.Min(cost, CostRemaining);
    }

    // Applies one stock movement of this lot (negative = out). Only the ledger calls it
    public void Apply(decimal quantity, decimal costAmount)
    {
        var newQuantity = QuantityRemaining + quantity;
        var newCost = CostRemaining + costAmount;
        if (newQuantity < 0 || newCost < 0)
            throw new DomainException("The lot does not hold that much.", TradeErrors.InsufficientLotStock);
        if (newQuantity == 0 && newCost != 0)
            throw new InvalidOperationException($"Lot {Id} would be empty with {newCost} cost left.");

        QuantityRemaining = newQuantity;
        CostRemaining = newCost;
        UpdateTimestamp();
    }
}
