using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;

namespace StockLedger.Posting;

// UnitCost is the cost of one typed unit: one box when a packaging is named
public sealed record ReceiptLineInput(Guid ProductId, decimal Quantity, decimal UnitCost, Guid? PackagingId = null, DateOnly? ExpiryDate = null);

public sealed record PaymentInput(Guid AccountId, decimal Amount);

public sealed record GoodsReceiptInput(
    DateOnly DocumentDate, ReceiptKind Kind, IReadOnlyList<ReceiptLineInput> Lines, Guid? SupplierId = null, IReadOnlyList<PaymentInput>? Payments = null);

// A saved draft. Version goes back with the post, so a draft changed meanwhile is not posted
public sealed record DraftDto(Guid Id, Guid Version);

internal static class ReceiptDrafts
{
    // Builds the domain draft: products must exist and quantities fit their units
    public static async Task<ReceiptDraft> BuildAsync(ProductResolver resolver, GoodsReceiptInput input, CancellationToken ct)
    {
        var products = input.Lines.Count == 0
            ? new Dictionary<Guid, ResolvedProduct>()
            : await resolver.LoadAsync(input.Lines.Select(l => l.ProductId), ct);
        var lines = input.Lines.Select(l => new ReceiptLineDraft(
            l.ProductId, l.PackagingId, l.Quantity,
            ProductResolver.ToBase(products[l.ProductId], l.Quantity, l.PackagingId), l.UnitCost, l.ExpiryDate)).ToList();
        return new ReceiptDraft(input.DocumentDate, input.Kind, input.SupplierId, lines,
            (input.Payments ?? []).Select(p => new PaymentDraft(p.AccountId, p.Amount)).ToList());
    }
}

public sealed record CreateGoodsReceiptCommand(GoodsReceiptInput Input);

public sealed class CreateGoodsReceiptCommandHandler(ITradeUnitOfWork uow, ProductResolver resolver)
{
    public async Task<DraftDto> Handle(CreateGoodsReceiptCommand command, CancellationToken ct)
    {
        var receipt = GoodsReceipt.CreateDraft(await ReceiptDrafts.BuildAsync(resolver, command.Input, ct));
        uow.GoodsReceipts.Add(receipt);
        await uow.SaveChangesAsync(ct);
        return new DraftDto(receipt.Id, receipt.AccessStamp);
    }
}

public sealed record PostGoodsReceiptCommand(Guid Id, Guid Version);

/// <summary>
/// Posts a receipt: one new lot and one + movement per line. For a purchase the supplier is credited the
/// total, and every payment moves money out and settles that much debt. Everything in one transaction,
/// or nothing.
/// </summary>
public sealed class PostGoodsReceiptCommandHandler(
    ITradeUnitOfWork uow, ITradeLedger ledger, LedgerWriter writer, ProductResolver resolver, IBusinessClock clock)
{
    public async Task<Result<string>> Handle(PostGoodsReceiptCommand command, CancellationToken ct)
    {
        await using var transaction = await uow.BeginTransactionAsync(ct);
        if (!await PostingRules.LockDraftAsync(ledger, DocumentType.GoodsReceipt, command.Id, command.Version, ct))
            return Result.Failure<string>(PostingRules.DraftChanged, TradeErrors.ConcurrentChange);

        var receipt = await uow.GoodsReceipts.Include(r => r.Lines).Include(r => r.Payments)
            .FirstOrDefaultAsync(r => r.Id == command.Id, ct);
        if (receipt is null) return Result.Failure<string>("Document not found", TradeErrors.DocumentNotFound);
        uow.ExpectVersion(receipt, command.Version);
        receipt.EnsureDraft();

        if (receipt.Lines.Count == 0)
            throw new DomainException("The receipt has no lines.", TradeErrors.DocumentEmpty);
        PostingRules.EnsureNotFuture(receipt.DocumentDate, clock);
        var supplierIsAlsoCustomer = await DocumentChecks.EnsureSupplierRulesAsync(uow, receipt, ct);
        await DocumentChecks.EnsureAccountsActiveAsync(uow, receipt.Payments.Select(p => p.AccountId), ct);

        var products = await resolver.LoadAsync(receipt.Lines.Select(l => l.ProductId), ct);
        foreach (var line in receipt.Lines)
        {
            var product = products[line.ProductId];
            ProductResolver.EnsureActive(product);
            // Rechecked: the unit or the packaging may have changed since the draft was saved
            if (ProductResolver.ToBase(product, line.Quantity, line.PackagingId) != line.QuantityBase)
                throw new DomainException($"{product.Product.Name}: the packaging changed since the draft was saved.", TradeErrors.QuantityPrecision);
            if (product.Product.TracksExpiry && line.ExpiryDate is null)
                throw new DomainException($"{product.Product.Name} needs an expiry date.", TradeErrors.ExpiryDateRequired);
        }

        var number = await ledger.NextNumberAsync(DocumentType.GoodsReceipt, ct);
        var batch = new LedgerBatch(new LedgerContext(DocumentType.GoodsReceipt, receipt.Id, number, receipt.DocumentDate, EntryKind.Posting));

        foreach (var line in receipt.Lines.OrderBy(l => l.LineNo))
        {
            var lot = Lot.Receive(line.ProductId, receipt.Id, line.Id, receipt.DocumentDate, line.ExpiryDate, line.QuantityBase, line.LineTotal);
            uow.Lots.Add(lot);
            batch.Stock(line.Id, lot, line.QuantityBase, line.LineTotal);
            receipt.AttachLot(line.Id, lot.Id);
        }

        if (receipt.Kind == ReceiptKind.Purchase)
        {
            var supplierId = receipt.SupplierId!.Value;
            batch.Counterparty(null, supplierId, -receipt.Total);
            foreach (var payment in receipt.Payments)
            {
                batch.Money(payment.Id, payment.AccountId, -payment.Amount);
                batch.Counterparty(payment.Id, supplierId, payment.Amount);
            }
        }

        var result = await writer.WriteAsync(batch, ct);
        if (receipt.Kind == ReceiptKind.Purchase && receipt.PaidTotal > 0)
        {
            // The receipt moved the supplier by -total +paid. Paid in full it did not move them at all
            if (result.CounterpartyBalances.TryGetValue(receipt.SupplierId!.Value, out var after))
                DocumentChecks.EnsureNoSupplierAdvance(after + receipt.Total - receipt.PaidTotal, after, supplierIsAlsoCustomer);
        }

        receipt.MarkPosted(number, clock.UtcNow);
        await uow.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result.Success(number);
    }
}
