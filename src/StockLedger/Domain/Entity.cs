namespace StockLedger.Domain;

public abstract class Entity
{
    // private set: the id is given by the constructor and never again. Equals and GetHashCode are
    // built on it, so a changing id would let an entity get lost inside a HashSet or Dictionary.
    public Guid Id { get; private set; }
    public DateTime CreatedAtUtc { get; protected set; }
    public DateTime UpdatedAtUtc { get; protected set; }

    protected Entity()
    {
        Id = Guid.CreateVersion7();
        CreatedAtUtc = DateTime.UtcNow;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void UpdateTimestamp() => UpdatedAtUtc = DateTime.UtcNow;

    public override bool Equals(object? obj)
    {
        if (obj is not Entity other) return false;
        if (ReferenceEquals(this, other)) return true;
        if (GetType() != other.GetType()) return false;
        return Id == other.Id;
    }

    public override int GetHashCode() => Id.GetHashCode();
}
