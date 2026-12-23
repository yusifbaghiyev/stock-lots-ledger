namespace StockLedger.Domain;

// Stable error codes. A client maps each one to its own text, so renaming one breaks that mapping.
public static class TradeErrors
{
    public const string InsufficientStock = "InsufficientStock";
    public const string InsufficientLotStock = "InsufficientLotStock";
    public const string InsufficientFunds = "InsufficientFunds";
    public const string OverpaymentNotAllowed = "OverpaymentNotAllowed";
    public const string CancelCreatesAdvance = "CancelCreatesAdvance";
    public const string SalePriceChanged = "SalePriceChanged";
    public const string ExpiryDateRequired = "ExpiryDateRequired";
    public const string QuantityPrecision = "QuantityPrecision";
    public const string FutureDate = "FutureDate";
    public const string DocumentEmpty = "DocumentEmpty";
    public const string DocumentNotDraft = "DocumentNotDraft";
    public const string DocumentNotPosted = "DocumentNotPosted";
    public const string DocumentNotFound = "DocumentNotFound";
    public const string ConcurrentChange = "ConcurrentChange";
    public const string ReasonRequired = "ReasonRequired";
    public const string SupplierRequired = "SupplierRequired";
    public const string SupplierNotAllowed = "SupplierNotAllowed";
    public const string CustomerRequired = "CustomerRequired";
    public const string NotASupplier = "NotASupplier";
    public const string NotACustomer = "NotACustomer";
    public const string RoleRequired = "RoleRequired";
    public const string InactiveProduct = "InactiveProduct";
    public const string InactiveCounterparty = "InactiveCounterparty";
    public const string InactiveAccount = "InactiveAccount";
    public const string ProductNotFound = "ProductNotFound";
    public const string PackagingNotFound = "PackagingNotFound";
    public const string CounterpartyNotFound = "CounterpartyNotFound";
    public const string AccountNotFound = "AccountNotFound";
}
