using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StockLedger.Domain;
using StockLedger.Posting;

namespace StockLedger.Persistence;

public class TradeUnitOfWork(TradeDbContext context) : ITradeUnitOfWork
{
    public DbSet<Unit> Units => context.Units;
    public DbSet<Product> Products => context.Products;
    public DbSet<Counterparty> Counterparties => context.Counterparties;
    public DbSet<MoneyAccount> MoneyAccounts => context.MoneyAccounts;
    public DbSet<Lot> Lots => context.Lots;
    public DbSet<StockMovement> StockMovements => context.StockMovements;
    public DbSet<CounterpartyEntry> CounterpartyEntries => context.CounterpartyEntries;
    public DbSet<MoneyEntry> MoneyEntries => context.MoneyEntries;
    public DbSet<GoodsReceipt> GoodsReceipts => context.GoodsReceipts;
    public DbSet<Sale> Sales => context.Sales;

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => context.SaveChangesAsync(cancellationToken);

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
        context.Database.BeginTransactionAsync(cancellationToken);

    public void ExpectVersion<TEntity>(TEntity entity, Guid version) where TEntity : class =>
        context.Entry(entity).Property(nameof(TradeDocument.AccessStamp)).OriginalValue = version;
}
