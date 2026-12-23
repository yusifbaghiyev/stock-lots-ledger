namespace StockLedger.Domain;

/// <summary>
/// Stock is always kept in the base unit. A packaging ("qutu" = 12 "ədəd") only converts what people type.
/// The purchase price is not stored here: cost lives on the lots, so a price change never rewrites the cost
/// of goods already in stock.
/// </summary>
public class Product : Entity
{
    public const int NameMaxLength = 200;

    public string Name { get; private set; } = null!;
    public Guid BaseUnitId { get; private set; }

    // Price of one base unit. A sale line may still change it by hand
    public decimal SalePrice { get; private set; }

    // When true, every receipt line of this product needs an expiry date
    public bool TracksExpiry { get; private set; }

    public bool IsActive { get; private set; }

    private readonly List<ProductPackaging> _packagings = [];
    public IReadOnlyCollection<ProductPackaging> Packagings => _packagings.AsReadOnly();

    private Product() { }

    public static Product Create(ProductData data)
    {
        var product = new Product { IsActive = true };
        product.Apply(data);
        return product;
    }

    public void Update(ProductData data)
    {
        Apply(data);
        UpdateTimestamp();
    }

    public void SetActive(bool isActive)
    {
        if (IsActive == isActive) return;
        IsActive = isActive;
        UpdateTimestamp();
    }

    public ProductPackaging AddPackaging(string name, decimal factor)
    {
        var packaging = new ProductPackaging(Id, name, factor);
        _packagings.Add(packaging);
        return packaging;
    }

    public ProductPackaging? FindPackaging(Guid? packagingId) =>
        packagingId is { } id ? _packagings.FirstOrDefault(p => p.Id == id) : null;

    /// <summary>
    /// Quantity typed by the user (in a packaging or the base unit) converted to the base unit, exactly.
    /// A result finer than a quantity can hold (1.5 x 1.333 = 1.9995) is refused, never rounded, or the lot
    /// would hold stock that was not received.
    /// </summary>
    public decimal ToBaseQuantity(decimal quantity, Guid? packagingId)
    {
        if (packagingId is null) return quantity;
        var packaging = FindPackaging(packagingId)
            ?? throw new DomainException("Unknown packaging for this product.", TradeErrors.PackagingNotFound);
        var quantityBase = quantity * packaging.Factor;
        if (!Money.HasAtMostDecimals(quantityBase, Money.QuantityDecimals))
            throw new DomainException($"{quantity} x {packaging.Factor} is not a whole quantity in {Money.QuantityDecimals} decimals.",
                TradeErrors.QuantityPrecision);
        return Money.RoundQuantity(quantityBase); // value unchanged (checked above), scale set to 3
    }

    private void Apply(ProductData data)
    {
        if (data.SalePrice < 0 || !Money.HasAtMostDecimals(data.SalePrice, Money.AmountDecimals))
            throw new DomainException("The sale price must be zero or more, in qəpik.", "InvalidPrice");

        Name = data.Name.Trim();
        BaseUnitId = data.BaseUnitId;
        SalePrice = data.SalePrice;
        TracksExpiry = data.TracksExpiry;
    }
}

public sealed record ProductData(string Name, Guid BaseUnitId, decimal SalePrice, bool TracksExpiry);

public class ProductPackaging : Entity
{
    public const int NameMaxLength = 50;

    public Guid ProductId { get; private set; }
    public string Name { get; private set; } = null!;

    // How many base units one packaging holds (1 qutu = 12 ədəd)
    public decimal Factor { get; private set; }

    private ProductPackaging() { }

    internal ProductPackaging(Guid productId, string name, decimal factor)
    {
        if (factor <= 1 || !Money.HasAtMostDecimals(factor, Money.QuantityDecimals))
            throw new DomainException("A packaging holds more than one base unit.", "InvalidFactor");
        ProductId = productId;
        Name = name.Trim();
        Factor = factor;
    }
}
