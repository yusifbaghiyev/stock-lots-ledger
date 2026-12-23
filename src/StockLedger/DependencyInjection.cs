using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockLedger.Persistence;
using StockLedger.Posting;

namespace StockLedger;

public static class DependencyInjection
{
    public static IServiceCollection AddStockLedger(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<TradeDbContext>(options => options
            .UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", TradeDbContext.Schema))
            .UseSnakeCaseNamingConvention());
        services.AddScoped<ITradeUnitOfWork, TradeUnitOfWork>();
        services.AddScoped<ITradeLedger, TradeLedger>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IBusinessClock, BakuBusinessClock>();

        services.AddScoped<LedgerWriter>();
        services.AddScoped<ProductResolver>();
        services.AddScoped<Reverser>();
        services.AddScoped<SalePoster>();
        services.AddScoped<CreateGoodsReceiptCommandHandler>();
        services.AddScoped<PostGoodsReceiptCommandHandler>();
        services.AddScoped<CreateSaleCommandHandler>();
        services.AddScoped<PostSaleCommandHandler>();
        services.AddScoped<CancelSaleCommandHandler>();
        return services;
    }
}
