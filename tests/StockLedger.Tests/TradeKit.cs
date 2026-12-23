using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockLedger.Domain;
using StockLedger.Persistence;
using StockLedger.Posting;

namespace StockLedger.Tests;

// What the database tests do over and over: make a product, receive it, sell it, read what was written
internal sealed class TradeKit(Database database)
{
    public static DateOnly Today => new BakuBusinessClock(TimeProvider.System).Today;

    public static ReceiptLineInput ReceiptLine(Guid product, decimal quantity, decimal unitCost, Guid? packaging = null, DateOnly? expiry = null) =>
        new(product, quantity, unitCost, packaging, expiry);

    public static SaleLineInput SaleLine(Guid product, decimal quantity, decimal? unitPrice = null, Guid? packaging = null) =>
        new(product, quantity, packaging, unitPrice);

    public static PaymentInput Payment(Guid account, decimal amount) => new(account, amount);

    // "OK", or the code a call was refused with
    public static async Task<string> CodeOf<T>(Task<T> call) where T : Result
    {
        try
        {
            var result = await call;
            return result.IsSuccess ? "OK" : result.Code!;
        }
        catch (DomainException e)
        {
            return e.Code!;
        }
        catch (ValidationException e)
        {
            return e.Code!;
        }
    }

    public static int NumberOf(string number) => int.Parse(number[(number.IndexOf('-') + 1)..], CultureInfo.InvariantCulture);

    public async Task<(Guid Id, Guid? Packaging)> ProductAsync(
        decimal salePrice = 2.10m, bool tracksExpiry = false, Guid? unit = null, string? packaging = null, decimal factor = 0)
    {
        var product = Product.Create(new ProductData(Unique("Product"), unit ?? database.Pieces, salePrice, tracksExpiry));
        var box = packaging is null ? null : product.AddPackaging(packaging, factor);
        await SaveAsync(product);
        return (product.Id, box?.Id);
    }

    public Task<Guid> SupplierAsync() => CounterpartyAsync(isCustomer: false, isSupplier: true);

    public Task<Guid> CustomerAsync(decimal? creditLimit = null) => CounterpartyAsync(isCustomer: true, isSupplier: false, creditLimit);

    public async Task<Guid> CounterpartyAsync(bool isCustomer, bool isSupplier, decimal? creditLimit = null)
    {
        var counterparty = Counterparty.Create(new CounterpartyData(Unique(isSupplier ? "Supplier" : "Customer"), isCustomer, isSupplier, creditLimit));
        await SaveAsync(counterparty);
        return counterparty.Id;
    }

    // A cash account of the test's own. Money comes in only through a paid sale, so that is how it is filled
    public async Task<Guid> AccountAsync(decimal holding = 0)
    {
        var account = MoneyAccount.Create(Unique("Cash"));
        await SaveAsync(account);
        if (holding > 0)
        {
            var (product, _) = await ProductAsync(salePrice: holding);
            await ReceiveAsync(null, [ReceiptLine(product, 1, 0m)]);
            await SellAsync(await CustomerAsync(), [SaleLine(product, 1)], [Payment(account.Id, holding)]);
        }

        return account.Id;
    }

    // No supplier: opening stock. With one: a purchase
    public Task<DraftDto> DraftReceiptAsync(
        Guid? supplier, IReadOnlyList<ReceiptLineInput> lines, IReadOnlyList<PaymentInput>? payments = null, DateOnly? date = null, ReceiptKind? kind = null) =>
        RunAsync<CreateGoodsReceiptCommandHandler, DraftDto>(handler => handler.Handle(new CreateGoodsReceiptCommand(new GoodsReceiptInput(
            date ?? Today, kind ?? (supplier is null ? ReceiptKind.Opening : ReceiptKind.Purchase), lines, supplier, payments)), default));

    public Task<Result<string>> PostReceiptAsync(DraftDto draft) =>
        RunAsync<PostGoodsReceiptCommandHandler, Result<string>>(handler => handler.Handle(new PostGoodsReceiptCommand(draft.Id, draft.Version), default));

    public async Task<(Guid Id, string Number)> ReceiveAsync(
        Guid? supplier, IReadOnlyList<ReceiptLineInput> lines, IReadOnlyList<PaymentInput>? payments = null, DateOnly? date = null)
    {
        var draft = await DraftReceiptAsync(supplier, lines, payments, date);
        var posted = await PostReceiptAsync(draft);
        Assert.True(posted.IsSuccess, posted.Error);
        return (draft.Id, posted.Value!);
    }

    public Task<DraftDto> DraftSaleAsync(
        Guid? customer, IReadOnlyList<SaleLineInput> lines, IReadOnlyList<PaymentInput>? payments = null, DateOnly? date = null) =>
        RunAsync<CreateSaleCommandHandler, DraftDto>(handler => handler.Handle(new CreateSaleCommand(new SaleInput(date ?? Today, lines, customer, payments)), default));

    public Task<Result<SalePostResultDto>> PostSaleAsync(DraftDto draft) =>
        RunAsync<PostSaleCommandHandler, Result<SalePostResultDto>>(handler => handler.Handle(new PostSaleCommand(draft.Id, draft.Version), default));

    public async Task<(Guid Id, SalePostResultDto Posted)> SellAsync(
        Guid? customer, IReadOnlyList<SaleLineInput> lines, IReadOnlyList<PaymentInput>? payments = null, DateOnly? date = null)
    {
        var draft = await DraftSaleAsync(customer, lines, payments, date);
        var posted = await PostSaleAsync(draft);
        Assert.True(posted.IsSuccess, posted.Error);
        return (draft.Id, posted.Value!);
    }

    public Task<Result> CancelSaleAsync(Guid id, Guid version, string reason = "test") =>
        RunAsync<CancelSaleCommandHandler, Result>(handler => handler.Handle(new CancelSaleCommand(id, version, reason), default));

    public Task<Sale> SaleAsync(Guid id) =>
        QueryAsync(db => db.Sales.AsNoTracking().Include(s => s.Lines).Include(s => s.Payments).SingleAsync(s => s.Id == id));

    public Task<GoodsReceipt> ReceiptAsync(Guid id) =>
        QueryAsync(db => db.GoodsReceipts.AsNoTracking().Include(r => r.Lines).SingleAsync(r => r.Id == id));

    // In the order a sale takes them
    public async Task<List<Lot>> LotsAsync(Guid product, bool includeEmpty = false)
    {
        var lots = await QueryAsync(db => db.Lots.AsNoTracking().Where(l => l.ProductId == product && (includeEmpty || l.QuantityRemaining > 0)).ToListAsync());
        return [.. Fefo.Order(lots)];
    }

    public Task<decimal> OnHandAsync(Guid product) =>
        QueryAsync(db => db.Lots.Where(l => l.ProductId == product).SumAsync(l => l.QuantityRemaining));

    // Rows written by one posting share a moment, so their order among themselves is not fixed
    public Task<List<StockMovement>> MovementsAsync(Guid product) =>
        QueryAsync(db => db.StockMovements.AsNoTracking().Where(m => m.ProductId == product).OrderBy(m => m.Id).ToListAsync());

    public Task<decimal> BalanceAsync(Guid counterparty) =>
        QueryAsync(db => db.Counterparties.Where(c => c.Id == counterparty).Select(c => c.Balance).SingleAsync());

    public Task<List<CounterpartyEntry>> EntriesAsync(Guid counterparty) =>
        QueryAsync(db => db.CounterpartyEntries.AsNoTracking().Where(e => e.CounterpartyId == counterparty).OrderBy(e => e.Id).ToListAsync());

    public Task<decimal> CashAsync(Guid account) =>
        QueryAsync(db => db.MoneyAccounts.Where(a => a.Id == account).Select(a => a.Balance).SingleAsync());

    public async Task ChangeAsync<TEntity>(Guid id, Action<TEntity> change) where TEntity : Entity
    {
        await using var scope = database.Scope();
        var db = scope.ServiceProvider.GetRequiredService<TradeDbContext>();
        change(await db.Set<TEntity>().SingleAsync(e => e.Id == id));
        await db.SaveChangesAsync();
    }

    public async Task<T> QueryAsync<T>(Func<TradeDbContext, Task<T>> query)
    {
        await using var scope = database.Scope();
        return await query(scope.ServiceProvider.GetRequiredService<TradeDbContext>());
    }

    private async Task<T> RunAsync<THandler, T>(Func<THandler, Task<T>> call) where THandler : notnull
    {
        await using var scope = database.Scope();
        return await call(scope.ServiceProvider.GetRequiredService<THandler>());
    }

    private async Task SaveAsync(object entity)
    {
        await using var scope = database.Scope();
        var db = scope.ServiceProvider.GetRequiredService<TradeDbContext>();
        db.Add(entity);
        await db.SaveChangesAsync();
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid().ToString("N")[..8]}";
}
