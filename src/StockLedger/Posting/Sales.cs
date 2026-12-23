using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;

namespace StockLedger.Posting;

// UnitPrice null: the product's own price
public sealed record SaleLineInput(Guid ProductId, decimal Quantity, Guid? PackagingId = null, decimal? UnitPrice = null);

public sealed record SaleInput(
    DateOnly DocumentDate, IReadOnlyList<SaleLineInput> Lines, Guid? CustomerId = null, IReadOnlyList<PaymentInput>? Payments = null);

public sealed record SalePostResultDto(string Number, decimal BalanceAfter, bool CreditLimitExceeded, Guid Version);

internal static class SaleDrafts
{
    // The product's price for one typed unit: sale price x packaging factor, in qəpik
    public static decimal ListPrice(Product product, Guid? packagingId)
    {
        if (packagingId is null) return product.SalePrice;
        var packaging = product.FindPackaging(packagingId)
            ?? throw new DomainException("Unknown packaging for this product.", TradeErrors.PackagingNotFound);
        return Money.Round(product.SalePrice * packaging.Factor);
    }

    public static async Task<SaleDraft> BuildAsync(ProductResolver resolver, SaleInput input, CancellationToken ct)
    {
        var products = input.Lines.Count == 0
            ? new Dictionary<Guid, ResolvedProduct>()
            : await resolver.LoadAsync(input.Lines.Select(l => l.ProductId), ct);
        var lines = input.Lines.Select(l =>
        {
            var resolved = products[l.ProductId];
            var listPrice = ListPrice(resolved.Product, l.PackagingId);
            return new SaleLineDraft(l.ProductId, l.PackagingId, l.Quantity,
                ProductResolver.ToBase(resolved, l.Quantity, l.PackagingId), listPrice, l.UnitPrice ?? listPrice);
        }).ToList();
        return new SaleDraft(input.DocumentDate, input.CustomerId, lines,
            (input.Payments ?? []).Select(p => new PaymentDraft(p.AccountId, p.Amount)).ToList());
    }
}

public sealed record CreateSaleCommand(SaleInput Input);

public sealed class CreateSaleCommandHandler(ITradeUnitOfWork uow, ProductResolver resolver)
{
    public async Task<DraftDto> Handle(CreateSaleCommand command, CancellationToken ct)
    {
        var sale = Sale.CreateDraft(await SaleDrafts.BuildAsync(resolver, command.Input, ct));
        uow.Sales.Add(sale);
        await uow.SaveChangesAsync(ct);
        return new DraftDto(sale.Id, sale.AccessStamp);
    }
}

public sealed record PostSaleCommand(Guid Id, Guid Version);

// Posts a sale in one transaction. The draft's own row is locked first, the rest is SalePoster's
public sealed class PostSaleCommandHandler(ITradeUnitOfWork uow, ITradeLedger ledger, SalePoster poster)
{
    public async Task<Result<SalePostResultDto>> Handle(PostSaleCommand command, CancellationToken ct)
    {
        await using var transaction = await uow.BeginTransactionAsync(ct);
        if (!await PostingRules.LockDraftAsync(ledger, DocumentType.Sale, command.Id, command.Version, ct))
            return Result.Failure<SalePostResultDto>(PostingRules.DraftChanged, TradeErrors.ConcurrentChange);

        var sale = await uow.Sales.Include(s => s.Lines).Include(s => s.Payments).FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (sale is null) return Result.Failure<SalePostResultDto>("Document not found", TradeErrors.DocumentNotFound);
        uow.ExpectVersion(sale, command.Version);
        sale.EnsureDraft();

        var result = await poster.PostAsync(sale, ct);
        await uow.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result.Success(result);
    }
}

/// <summary>
/// The posting of a sale draft from its checks on: products, prices, the number, the lots (first expired first,
/// only those received by the sale's date), the customer's balance, the accounts and the ledger rows.
/// The caller has begun the transaction and locked the draft's own row. It saves and commits.
/// </summary>
public sealed class SalePoster(ITradeUnitOfWork uow, ITradeLedger ledger, LedgerWriter writer, ProductResolver resolver, IBusinessClock clock)
{
    public async Task<SalePostResultDto> PostAsync(Sale sale, CancellationToken ct)
    {
        if (sale.Lines.Count == 0) throw new DomainException("The sale has no lines.", TradeErrors.DocumentEmpty);
        PostingRules.EnsureNotFuture(sale.DocumentDate, clock);
        var customer = await DocumentChecks.EnsureCustomerAsync(uow, sale.CustomerId, ct);
        var customerId = sale.CustomerId!.Value;
        await DocumentChecks.EnsureAccountsActiveAsync(uow, sale.Payments.Select(p => p.AccountId), ct);

        var products = await resolver.LoadAsync(sale.Lines.Select(l => l.ProductId), ct);
        foreach (var line in sale.Lines)
        {
            var product = products[line.ProductId];
            ProductResolver.EnsureActive(product);
            if (ProductResolver.ToBase(product, line.Quantity, line.PackagingId) != line.QuantityBase)
                throw new DomainException($"{product.Product.Name}: the packaging changed since the draft was saved.", TradeErrors.QuantityPrecision);
            // A draft written at an old price is not posted at it silently
            if (SaleDrafts.ListPrice(product.Product, line.PackagingId) != line.ListPrice)
                throw new DomainException($"{product.Product.Name}: the price changed since the draft was saved.", TradeErrors.SalePriceChanged);
        }

        var number = await ledger.NextNumberAsync(DocumentType.Sale, ct);
        var lots = await ledger.LockAvailableLotsAsync(sale.Lines.Select(l => l.ProductId).Distinct().ToList(), sale.DocumentDate, ct);
        var balanceBefore = await ledger.LockCounterpartyBalanceAsync(customerId, ct);

        var batch = new LedgerBatch(new LedgerContext(DocumentType.Sale, sale.Id, number, sale.DocumentDate, EntryKind.Posting));
        var lines = sale.Lines.OrderBy(l => l.LineNo).ToList();
        Fefo.EnsureAvailable(lines.Select(l => (l.ProductId, l.QuantityBase)), lots);
        foreach (var line in lines)
            sale.RecordCost(line.Id, Fefo.TakeOut(batch, line.Id, line.ProductId, line.QuantityBase, lots));

        batch.Counterparty(null, customerId, sale.Total);
        foreach (var payment in sale.Payments)
        {
            batch.Money(payment.Id, payment.AccountId, payment.Amount);
            batch.Counterparty(payment.Id, customerId, -payment.Amount);
        }

        var balanceAfter = balanceBefore + sale.Total - sale.PaidTotal;
        DocumentChecks.EnsureNoCustomerAdvance(balanceBefore, balanceAfter, customer);
        var result = await writer.WriteAsync(batch, ct);
        if (result.CounterpartyBalances.TryGetValue(customerId, out var written) && written != balanceAfter)
            throw new InvalidOperationException($"Customer balance {written} differs from the expected {balanceAfter}.");

        sale.RecordBalances(balanceBefore, balanceAfter);
        sale.MarkPosted(number, clock.UtcNow);
        // Over the credit limit is a warning for the seller, not a refusal
        return new SalePostResultDto(number, balanceAfter, customer.CreditLimit is { } limit && balanceAfter > limit, sale.AccessStamp);
    }
}

public sealed record CancelSaleCommand(Guid Id, Guid Version, string Reason);

// Cancels a posted sale: goods back to the same lots, debt and money back
public sealed class CancelSaleCommandHandler(ITradeUnitOfWork uow, ITradeLedger ledger, Reverser reverser, IBusinessClock clock)
{
    public async Task<Result> Handle(CancelSaleCommand command, CancellationToken ct)
    {
        await using var transaction = await uow.BeginTransactionAsync(ct);
        if (!await PostingRules.LockPostedAsync(ledger, DocumentType.Sale, command.Id, command.Version, ct))
            return Result.Failure(PostingRules.DocumentChanged, TradeErrors.ConcurrentChange);
        var sale = await uow.Sales.FirstOrDefaultAsync(s => s.Id == command.Id, ct);
        if (sale is null) return Result.Failure("Document not found", TradeErrors.DocumentNotFound);
        uow.ExpectVersion(sale, command.Version);
        sale.EnsurePosted();

        var customerId = sale.CustomerId!.Value;
        var isAlsoSupplier = await uow.Counterparties.Where(c => c.Id == customerId).Select(c => c.IsSupplier).FirstAsync(ct);
        var result = await reverser.ReverseAsync(sale, clock.Today, ct);
        // The debt was settled by a later payment: cancelling the sale alone would leave the customer with
        // an advance, so that payment is cancelled first. Not for a customer who is also a supplier, and not
        // when the balance only returns to where it was before the sale.
        if (!isAlsoSupplier && result.CounterpartyBalances.TryGetValue(customerId, out var balance)
            && balance < Math.Min(0, sale.BalanceBefore ?? 0))
            throw new DomainException("Cancelling this sale would leave the customer in advance; cancel their payment first.",
                TradeErrors.CancelCreatesAdvance);

        sale.MarkReversed(command.Reason, clock.UtcNow);
        await uow.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result.Success();
    }
}
