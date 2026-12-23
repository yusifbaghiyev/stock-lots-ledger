namespace StockLedger.Domain;

/// <summary>
/// A customer, a supplier, or both. One signed balance: + they owe us, − we owe them.
/// Balance is a cache of the sum of the counterparty's ledger rows. Only the ledger writes it, in the same
/// transaction as the row, never this class.
/// </summary>
public class Counterparty : Entity
{
    public const int NameMaxLength = 200;

    public string Name { get; private set; } = null!;
    public bool IsCustomer { get; private set; }
    public bool IsSupplier { get; private set; }
    public decimal? CreditLimit { get; private set; }
    public decimal Balance { get; private set; }
    public bool IsActive { get; private set; }

    private Counterparty() { }

    public static Counterparty Create(CounterpartyData data)
    {
        if (!data.IsCustomer && !data.IsSupplier)
            throw new DomainException("Choose customer, supplier or both.", TradeErrors.RoleRequired);
        if (data.CreditLimit is { } limit && (limit < 0 || !Money.HasAtMostDecimals(limit, Money.AmountDecimals)))
            throw new DomainException("The credit limit must be zero or more, in qəpik.", "InvalidCreditLimit");

        return new Counterparty
        {
            Name = data.Name.Trim(),
            IsCustomer = data.IsCustomer,
            IsSupplier = data.IsSupplier,
            CreditLimit = data.CreditLimit,
            IsActive = true,
        };
    }

    public void SetActive(bool isActive)
    {
        if (IsActive == isActive) return;
        IsActive = isActive;
        UpdateTimestamp();
    }
}

public sealed record CounterpartyData(string Name, bool IsCustomer, bool IsSupplier, decimal? CreditLimit = null);
