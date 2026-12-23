using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using StockLedger;
using StockLedger.Api;
using StockLedger.Posting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddStockLedger(builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured"));
builder.Services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    // A request without its lines is refused when it is read, not when the lines are used
    json.SerializerOptions.RespectNullableAnnotations = true;
    json.SerializerOptions.RespectRequiredConstructorParameters = true;
});
builder.Services.Configure<RouteHandlerOptions>(routes => routes.ThrowOnBadRequest = true);

var app = builder.Build();
app.Use(Errors.HandleAsync);
await SampleData.EnsureAsync(app.Services);

// The ids to use in the other calls
app.MapGet("/catalog", async (ITradeUnitOfWork uow, CancellationToken ct) => new
{
    products = await uow.Products.AsNoTracking().OrderBy(p => p.Name)
        .Select(p => new { p.Id, p.Name, p.SalePrice, p.TracksExpiry, packagings = p.Packagings.Select(k => new { k.Id, k.Name, k.Factor }) })
        .ToListAsync(ct),
    counterparties = await uow.Counterparties.AsNoTracking().OrderBy(c => c.Name)
        .Select(c => new { c.Id, c.Name, c.IsCustomer, c.IsSupplier, c.Balance }).ToListAsync(ct),
    accounts = await uow.MoneyAccounts.AsNoTracking().OrderBy(a => a.Name)
        .Select(a => new { a.Id, a.Name, a.Balance }).ToListAsync(ct),
});

app.MapPost("/goods-receipts", (GoodsReceiptInput input, CreateGoodsReceiptCommandHandler handler, CancellationToken ct) =>
    handler.Handle(new CreateGoodsReceiptCommand(input), ct));

app.MapPost("/goods-receipts/{id:guid}/post", async (Guid id, PostBody body, PostGoodsReceiptCommandHandler handler, CancellationToken ct) =>
{
    var result = await handler.Handle(new PostGoodsReceiptCommand(id, body.Version), ct);
    return Errors.ToHttp(result, new { number = result.Value });
});

app.MapPost("/sales", (SaleInput input, CreateSaleCommandHandler handler, CancellationToken ct) =>
    handler.Handle(new CreateSaleCommand(input), ct));

app.MapPost("/sales/{id:guid}/post", async (Guid id, PostBody body, PostSaleCommandHandler handler, CancellationToken ct) =>
{
    var result = await handler.Handle(new PostSaleCommand(id, body.Version), ct);
    return Errors.ToHttp(result, result.Value);
});

app.MapPost("/sales/{id:guid}/cancel", async (Guid id, CancelBody body, CancelSaleCommandHandler handler, CancellationToken ct) =>
    Errors.ToHttp(await handler.Handle(new CancelSaleCommand(id, body.Version, body.Reason), ct)));

app.MapGet("/products/{id:guid}/stock", async (Guid id, ITradeUnitOfWork uow, CancellationToken ct) =>
{
    var product = await uow.Products.Where(p => p.Id == id).Select(p => p.Name).FirstOrDefaultAsync(ct);
    if (product is null) return Results.NotFound();

    var lots = await uow.Lots.AsNoTracking().Where(l => l.ProductId == id && l.QuantityRemaining > 0).ToListAsync(ct);
    // Listed in the order a sale will take them
    return Results.Ok(new
    {
        product,
        quantity = lots.Sum(l => l.QuantityRemaining),
        valueAtCost = lots.Sum(l => l.CostRemaining),
        lots = Fefo.Order(lots).Select(l => new { l.Id, l.ReceivedDate, l.ExpiryDate, l.UnitCost, l.QuantityReceived, l.QuantityRemaining, l.CostRemaining }),
    });
});

app.MapGet("/customers/{id:guid}/balance", async (Guid id, ITradeUnitOfWork uow, CancellationToken ct) =>
{
    var customer = await uow.Counterparties.AsNoTracking().Where(c => c.Id == id && c.IsCustomer)
        .Select(c => new { c.Name, c.Balance, c.CreditLimit }).FirstOrDefaultAsync(ct);
    if (customer is null) return Results.NotFound();

    // The balance is the sum of these rows. One posting's rows are written in the same millisecond, where the
    // order of two ids is chance, so a document's own amount is put first and its payments after it.
    var written = await uow.CounterpartyEntries.AsNoTracking().Where(e => e.CounterpartyId == id).ToListAsync(ct);
    var entries = written
        .GroupBy(e => (e.DocumentId, e.EntryKind))
        .OrderBy(g => g.Min(e => e.Id))
        .SelectMany(g => g.OrderBy(e => e.DocumentLineId is not null).ThenBy(e => e.Id))
        .Select(e => new { e.EntryDate, e.EntryKind, e.DocumentNumber, e.Amount });
    return Results.Ok(new { customer.Name, customer.Balance, customer.CreditLimit, entries });
});

app.Run();

internal sealed record PostBody(Guid Version);

internal sealed record CancelBody(Guid Version, string Reason);
