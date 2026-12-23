using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StockLedger.Domain;

namespace StockLedger.Posting;

public interface ITradeUnitOfWork
{
    DbSet<Unit> Units { get; }
    DbSet<Product> Products { get; }
    DbSet<Counterparty> Counterparties { get; }
    DbSet<MoneyAccount> MoneyAccounts { get; }
    DbSet<Lot> Lots { get; }
    DbSet<StockMovement> StockMovements { get; }
    DbSet<CounterpartyEntry> CounterpartyEntries { get; }
    DbSet<MoneyEntry> MoneyEntries { get; }
    DbSet<GoodsReceipt> GoodsReceipts { get; }
    DbSet<Sale> Sales { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

    // The version the client last read (the document's AccessStamp). The save then fails if anyone changed
    // the document in between.
    void ExpectVersion<TEntity>(TEntity entity, Guid version) where TEntity : class;
}
