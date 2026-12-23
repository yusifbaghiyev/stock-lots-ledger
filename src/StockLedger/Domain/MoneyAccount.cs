namespace StockLedger.Domain;

/// <summary>
/// A cash box, a card terminal or a bank account. Balance is a cache of the sum of the account's ledger rows,
/// written only by the ledger in the posting transaction, and never negative: a CHECK in the database backs
/// the rule.
/// </summary>
public class MoneyAccount : Entity
{
    public const int NameMaxLength = 60;

    public string Name { get; private set; } = null!;
    public decimal Balance { get; private set; }
    public bool IsActive { get; private set; }

    private MoneyAccount() { }

    public static MoneyAccount Create(string name) => new() { Name = name.Trim(), IsActive = true };

    public void Deactivate()
    {
        IsActive = false;
        UpdateTimestamp();
    }
}
