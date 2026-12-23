using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockLedger.Domain;

namespace StockLedger.Persistence.Configurations;

// The three ledgers are append-only: a trigger created in the migration rejects UPDATE, DELETE and TRUNCATE
// on them. Foreign keys use RESTRICT: nothing a ledger row points at may disappear.

internal sealed class LotConfiguration : IEntityTypeConfiguration<Lot>
{
    public void Configure(EntityTypeBuilder<Lot> b)
    {
        b.ToTable("lots", t =>
        {
            t.HasCheckConstraint("ck_lots_remaining_non_negative", "quantity_remaining >= 0 AND cost_remaining >= 0");
            t.HasCheckConstraint("ck_lots_remaining_within_received", "quantity_remaining <= quantity_received");
            t.HasCheckConstraint("ck_lots_received_positive", "quantity_received > 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.UnitCost).HasPrecision(18, 4);
        b.Property(x => x.QuantityReceived).HasPrecision(18, 3);
        b.Property(x => x.QuantityRemaining).HasPrecision(18, 3);
        b.Property(x => x.CostRemaining).HasPrecision(18, 2);

        // What a sale reads: a product's lots that still hold stock
        b.HasIndex(x => x.ProductId).HasFilter("quantity_remaining > 0").HasDatabaseName("ix_lots_product_id_available");
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<GoodsReceipt>().WithMany().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class LedgerColumns
{
    public static void Configure<T>(EntityTypeBuilder<T> b) where T : LedgerEntry
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.EntryKind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(30);
        b.Property(x => x.DocumentNumber).IsRequired().HasMaxLength(20);
        b.HasIndex(x => new { x.DocumentType, x.DocumentId });
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> b)
    {
        b.ToTable("stock_movements", t => t.HasCheckConstraint("ck_stock_movements_quantity_non_zero", "quantity <> 0"));
        LedgerColumns.Configure(b);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.CostAmount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.ProductId, x.EntryDate });
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Lot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CounterpartyEntryConfiguration : IEntityTypeConfiguration<CounterpartyEntry>
{
    public void Configure(EntityTypeBuilder<CounterpartyEntry> b)
    {
        b.ToTable("counterparty_entries", t => t.HasCheckConstraint("ck_counterparty_entries_amount_non_zero", "amount <> 0"));
        LedgerColumns.Configure(b);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.CounterpartyId, x.EntryDate });
        b.HasOne<Counterparty>().WithMany().HasForeignKey(x => x.CounterpartyId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MoneyEntryConfiguration : IEntityTypeConfiguration<MoneyEntry>
{
    public void Configure(EntityTypeBuilder<MoneyEntry> b)
    {
        b.ToTable("money_entries", t => t.HasCheckConstraint("ck_money_entries_amount_non_zero", "amount <> 0"));
        LedgerColumns.Configure(b);
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasIndex(x => new { x.AccountId, x.EntryDate });
        b.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DocumentCounterConfiguration : IEntityTypeConfiguration<DocumentCounter>
{
    public void Configure(EntityTypeBuilder<DocumentCounter> b)
    {
        b.ToTable("document_counters");
        b.HasKey(x => x.DocumentType);
        b.Property(x => x.DocumentType).HasMaxLength(30);
    }
}
