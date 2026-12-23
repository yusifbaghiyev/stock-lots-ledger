namespace StockLedger.Domain;

// All enums are stored as text: renaming a member is a data migration.

public enum DocumentStatus
{
    Draft = 0,
    Posted = 1,
    Reversed = 2,
}

public enum DocumentType
{
    GoodsReceipt = 0,
    Sale = 1,
}

public enum EntryKind
{
    Posting = 0,
    Reversal = 1,
}

public enum ReceiptKind
{
    // Bought from a supplier: supplier debt and payments
    Purchase = 0,

    // The stock a business already has on the day it starts: lots only, no supplier, no money
    Opening = 1,
}
