using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;

namespace StockLedger.Posting;

// The checked customer: the credit limit, and whether they are a supplier too
internal sealed record CustomerFacts(decimal? CreditLimit, bool IsAlsoSupplier);

/// <summary>
/// Reference checks shared by the posting handlers.
///
/// The "no advance" rules are for counterparties with one role. Someone who is both a customer and a supplier
/// nets in one balance, so either sign is a normal state for them: we may owe them for goods they delivered
/// while they buy from us. For them the rules are off.
/// </summary>
internal static class DocumentChecks
{
    // Returns whether the receipt's supplier is also a customer
    public static async Task<bool> EnsureSupplierRulesAsync(ITradeUnitOfWork uow, GoodsReceipt receipt, CancellationToken ct)
    {
        if (receipt.Kind == ReceiptKind.Opening)
        {
            if (receipt.SupplierId is not null || receipt.Payments.Count > 0)
                throw new DomainException("Opening stock has no supplier and no payment.", TradeErrors.SupplierNotAllowed);
            return false;
        }

        if (receipt.SupplierId is not { } supplierId)
            throw new DomainException("A purchase needs a supplier.", TradeErrors.SupplierRequired);
        var supplier = await uow.Counterparties.AsNoTracking()
            .Where(c => c.Id == supplierId).Select(c => new { c.IsActive, c.IsSupplier, c.IsCustomer }).FirstOrDefaultAsync(ct)
            ?? throw new DomainException("Supplier not found", TradeErrors.CounterpartyNotFound);
        if (!supplier.IsActive) throw new DomainException("The supplier is deactivated.", TradeErrors.InactiveCounterparty);
        if (!supplier.IsSupplier) throw new DomainException("This counterparty is not a supplier.", TradeErrors.NotASupplier);
        return supplier.IsCustomer;
    }

    // The sale's customer: required, active, a customer
    public static async Task<CustomerFacts> EnsureCustomerAsync(ITradeUnitOfWork uow, Guid? customerId, CancellationToken ct)
    {
        if (customerId is not { } id)
            throw new DomainException("A sale needs a customer.", TradeErrors.CustomerRequired);
        var customer = await uow.Counterparties.AsNoTracking()
            .Where(c => c.Id == id).Select(c => new { c.IsActive, c.IsCustomer, c.IsSupplier, c.CreditLimit }).FirstOrDefaultAsync(ct)
            ?? throw new DomainException("Customer not found", TradeErrors.CounterpartyNotFound);
        if (!customer.IsActive) throw new DomainException("The customer is deactivated.", TradeErrors.InactiveCounterparty);
        if (!customer.IsCustomer) throw new DomainException("This counterparty is not a customer.", TradeErrors.NotACustomer);
        return new CustomerFacts(customer.CreditLimit, customer.IsSupplier);
    }

    // Money a customer pays may not leave them in advance: the balance may not end below zero. If it was
    // already below (in the full system a manual correction can do that), it may not go lower.
    public static void EnsureNoCustomerAdvance(decimal balanceBefore, decimal balanceAfter, CustomerFacts customer)
    {
        if (!customer.IsAlsoSupplier && balanceAfter < Math.Min(0, balanceBefore))
            throw new DomainException("The payment is more than the customer owes.", TradeErrors.OverpaymentNotAllowed);
    }

    // The mirror for suppliers: paying more than we owe would leave them owing us an advance
    public static void EnsureNoSupplierAdvance(decimal balanceBefore, decimal balanceAfter, bool isAlsoCustomer)
    {
        if (!isAlsoCustomer && balanceAfter > Math.Max(0, balanceBefore))
            throw new DomainException("The payment is more than what is owed to the supplier.", TradeErrors.OverpaymentNotAllowed);
    }

    public static async Task EnsureAccountsActiveAsync(ITradeUnitOfWork uow, IEnumerable<Guid> accountIds, CancellationToken ct)
    {
        var ids = accountIds.Distinct().ToList();
        if (ids.Count == 0) return;
        var accounts = await uow.MoneyAccounts.AsNoTracking().Where(a => ids.Contains(a.Id)).Select(a => new { a.Id, a.IsActive }).ToListAsync(ct);
        if (accounts.Count != ids.Count) throw new DomainException("Account not found", TradeErrors.AccountNotFound);
        if (accounts.Any(a => !a.IsActive)) throw new DomainException("The account is deactivated.", TradeErrors.InactiveAccount);
    }
}
