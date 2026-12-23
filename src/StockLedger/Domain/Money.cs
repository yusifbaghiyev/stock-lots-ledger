namespace StockLedger.Domain;

/// <summary>
/// The one place where amounts, quantities and unit costs are rounded. Half away from zero, the way people
/// round money by hand. Amounts 2 decimals, quantities 3, unit costs 4. No float or double for money.
/// </summary>
public static class Money
{
    public const int AmountDecimals = 2;
    public const int QuantityDecimals = 3;
    public const int UnitCostDecimals = 4;

    public static decimal Round(decimal amount) =>
        Math.Round(amount, AmountDecimals, MidpointRounding.AwayFromZero);

    public static decimal RoundQuantity(decimal quantity) =>
        Math.Round(quantity, QuantityDecimals, MidpointRounding.AwayFromZero);

    public static decimal RoundUnitCost(decimal unitCost) =>
        Math.Round(unitCost, UnitCostDecimals, MidpointRounding.AwayFromZero);

    // Quantity times unit price or cost, rounded once at line level
    public static decimal LineTotal(decimal quantity, decimal unitPrice) => Round(quantity * unitPrice);

    public static bool HasAtMostDecimals(decimal value, int decimals) =>
        decimal.Round(value, decimals) == value;
}
