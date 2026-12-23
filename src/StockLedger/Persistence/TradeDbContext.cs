using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;

namespace StockLedger.Persistence;

// One context for everything: a sale must write stock, debt and money in one transaction, which only a
// single context and connection can do.
public class TradeDbContext(DbContextOptions<TradeDbContext> options) : DbContext(options)
{
    public const string Schema = "trade";

    public DbSet<Unit> Units => Set<Unit>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Counterparty> Counterparties => Set<Counterparty>();
    public DbSet<MoneyAccount> MoneyAccounts => Set<MoneyAccount>();
    public DbSet<Lot> Lots => Set<Lot>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<CounterpartyEntry> CounterpartyEntries => Set<CounterpartyEntry>();
    public DbSet<MoneyEntry> MoneyEntries => Set<MoneyEntry>();
    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<DocumentCounter> DocumentCounters => Set<DocumentCounter>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TradeDbContext).Assembly);
    }
}

// The last number given to each document type (gapless, see TradeLedger.NextNumberAsync)
public class DocumentCounter
{
    public string DocumentType { get; set; } = null!;
    public long LastNumber { get; set; }
}
