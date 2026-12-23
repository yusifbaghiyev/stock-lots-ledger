using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;
using StockLedger.Persistence;

namespace StockLedger.Api;

internal static class SampleData
{
    // Applies the migration and, in an empty database, adds a few rows to try the endpoints with
    public static async Task EnsureAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TradeDbContext>();
        await db.Database.MigrateAsync();
        if (await db.Products.AnyAsync()) return;

        var piece = Unit.Create("ədəd", decimals: 0);
        var tea = Product.Create(new ProductData("Black tea 100 g", piece.Id, SalePrice: 2.10m, TracksExpiry: true));
        tea.AddPackaging("qutu", factor: 12);
        db.AddRange(
            piece,
            tea,
            Counterparty.Create(new CounterpartyData("Tea wholesaler", IsCustomer: false, IsSupplier: true)),
            Counterparty.Create(new CounterpartyData("Corner shop", IsCustomer: true, IsSupplier: false, CreditLimit: 500m)),
            MoneyAccount.Create("Cash"));
        await db.SaveChangesAsync();
    }
}
