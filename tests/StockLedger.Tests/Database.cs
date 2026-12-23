using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockLedger.Domain;
using StockLedger.Persistence;
using Testcontainers.PostgreSql;

namespace StockLedger.Tests;

/// <summary>
/// One PostgreSQL container for all the tests that need a database, with the migration applied.
/// The tests do not clean up after each other: each one makes its own products, customers and accounts.
/// </summary>
public sealed class Database : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
    private ServiceProvider _services = null!;

    public string ConnectionString => _postgres.GetConnectionString();

    public Guid Pieces { get; private set; }

    public Guid Kilos { get; private set; }

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _services = new ServiceCollection().AddStockLedger(ConnectionString).BuildServiceProvider();

        await using var scope = Scope();
        var db = scope.ServiceProvider.GetRequiredService<TradeDbContext>();
        await db.Database.MigrateAsync();

        var pieces = Unit.Create("ədəd", 0);
        var kilos = Unit.Create("kq", 3);
        db.AddRange(pieces, kilos);
        await db.SaveChangesAsync();
        (Pieces, Kilos) = (pieces.Id, kilos.Id);
    }

    public async Task DisposeAsync()
    {
        await _services.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    // A scope is what one HTTP request would be: its own context, connection and transaction
    public AsyncServiceScope Scope() => _services.CreateAsyncScope();
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<Database>
{
    public const string Name = "database";
}
