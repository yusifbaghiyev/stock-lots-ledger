using System.Globalization;
using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;

namespace StockLedger.Posting;

// Checks shared by every document type
public static class PostingRules
{
    public static void EnsureNotFuture(DateOnly documentDate, IBusinessClock clock)
    {
        if (documentDate > clock.Today)
            throw new DomainException("A document cannot be dated in the future.", TradeErrors.FutureDate);
    }

    public const string DraftChanged = "The document was changed or posted meanwhile.";

    /// <summary>
    /// Posting a draft takes the draft's own row first and checks the version the screen sent. A second post
    /// of the same draft (a double click, two tabs) waits for the first and then answers ConcurrentChange,
    /// instead of running a posting that fails on what the first one took. False: changed.
    /// </summary>
    public static async Task<bool> LockDraftAsync(ITradeLedger ledger, DocumentType type, Guid id, Guid version, CancellationToken ct) =>
        await ledger.LockDocumentAsync(type, id, ct) is not { } stamp || stamp == version;

    public const string DocumentChanged = "The document was changed or cancelled meanwhile.";

    // Cancelling takes the document's own row first the same way, so the ledger is never mirrored twice
    public static Task<bool> LockPostedAsync(ITradeLedger ledger, DocumentType type, Guid id, Guid version, CancellationToken ct) =>
        LockDraftAsync(ledger, type, id, version, ct);
}

// A product with what posting needs to convert and check its quantities
public sealed record ResolvedProduct(Product Product, Unit BaseUnit);

/// <summary>
/// Loads the products a document names (with packagings and base units) and turns typed quantities into base
/// quantities, refusing what the unit cannot hold (1.5 pieces).
/// </summary>
public sealed class ProductResolver(ITradeUnitOfWork unitOfWork)
{
    public async Task<IReadOnlyDictionary<Guid, ResolvedProduct>> LoadAsync(IEnumerable<Guid> productIds, CancellationToken ct)
    {
        var ids = productIds.Distinct().ToList();
        var products = await unitOfWork.Products
            .Include(p => p.Packagings)
            .Where(p => ids.Contains(p.Id))
            .ToListAsync(ct);
        if (products.Count != ids.Count)
            throw new DomainException("A product on the document does not exist.", TradeErrors.ProductNotFound);

        var unitIds = products.Select(p => p.BaseUnitId).Distinct().ToList();
        var units = await unitOfWork.Units.Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        return products.ToDictionary(p => p.Id, p => new ResolvedProduct(p, units[p.BaseUnitId]));
    }

    public static decimal ToBase(ResolvedProduct resolved, decimal quantity, Guid? packagingId)
    {
        if (quantity <= 0 || !Money.HasAtMostDecimals(quantity, Money.QuantityDecimals))
            throw new DomainException("A quantity must be positive, with up to 3 decimals.", TradeErrors.QuantityPrecision);

        var quantityBase = resolved.Product.ToBaseQuantity(quantity, packagingId);
        if (!resolved.BaseUnit.Accepts(quantityBase))
            throw new DomainException(
                $"{resolved.Product.Name}: {quantityBase} {resolved.BaseUnit.Name} is not a valid quantity for this unit.",
                TradeErrors.QuantityPrecision);
        return quantityBase;
    }

    public static void EnsureActive(ResolvedProduct resolved)
    {
        if (!resolved.Product.IsActive)
            throw new DomainException($"{resolved.Product.Name} is deactivated.", TradeErrors.InactiveProduct);
    }
}

/// <summary>
/// First expired, first out: earliest expiry first, lots without an expiry last, then the oldest receipt,
/// then the id, which settles a tie the same way every time. One line may span several lots.
/// </summary>
public static class Fefo
{
    public static IEnumerable<Lot> Order(IEnumerable<Lot> lots) =>
        lots.OrderBy(l => l.ExpiryDate is null)
            .ThenBy(l => l.ExpiryDate)
            .ThenBy(l => l.ReceivedDate)
            .ThenBy(l => l.Id);

    // Refuses the posting before anything is taken, when the lots do not hold what the document needs:
    // one error that lists every short product.
    public static void EnsureAvailable(IEnumerable<(Guid ProductId, decimal QuantityBase)> needs, IReadOnlyCollection<Lot> lots)
    {
        var shortages = needs
            .GroupBy(n => n.ProductId)
            .Select(g => (ProductId: g.Key, Needed: g.Sum(n => n.QuantityBase),
                          Available: lots.Where(l => l.ProductId == g.Key).Sum(l => l.QuantityRemaining)))
            .Where(x => x.Needed > x.Available)
            .ToList();
        if (shortages.Count == 0) return;

        var errors = shortages.ToDictionary(
            s => s.ProductId.ToString(),
            s => new[]
            {
                "needed:" + s.Needed.ToString("0.000", CultureInfo.InvariantCulture),
                "available:" + s.Available.ToString("0.000", CultureInfo.InvariantCulture),
            });
        throw new ValidationException(errors, TradeErrors.InsufficientStock);
    }

    // Takes the quantity out of the product's lots into the batch and returns the cost taken.
    // EnsureAvailable must have passed for the whole document.
    public static decimal TakeOut(LedgerBatch batch, Guid lineId, Guid productId, decimal quantityBase, IEnumerable<Lot> lots)
    {
        var need = quantityBase;
        var cost = 0m;
        foreach (var lot in Order(lots.Where(l => l.ProductId == productId && l.QuantityRemaining > 0)))
        {
            var take = Math.Min(need, lot.QuantityRemaining);
            var takeCost = lot.CostOf(take);
            batch.Stock(lineId, lot, -take, -takeCost);
            cost += takeCost;
            need -= take;
            if (need == 0) return cost;
        }
        throw new InvalidOperationException($"FEFO ran out of stock for {productId}; EnsureAvailable should have refused.");
    }
}
