namespace StockLedger.Domain;

// A unit of measure. Decimals is how precise a quantity may be: 0 for pieces, 3 for kg.
public class Unit : Entity
{
    public const int NameMaxLength = 30;

    public string Name { get; private set; } = null!;
    public int Decimals { get; private set; }

    private Unit() { }

    public static Unit Create(string name, int decimals)
    {
        if (decimals is < 0 or > Money.QuantityDecimals)
            throw new DomainException($"A unit allows 0 to {Money.QuantityDecimals} decimals.", "InvalidDecimals");
        return new Unit { Name = name.Trim(), Decimals = decimals };
    }

    public bool Accepts(decimal quantityBase) => Money.HasAtMostDecimals(quantityBase, Decimals);
}
