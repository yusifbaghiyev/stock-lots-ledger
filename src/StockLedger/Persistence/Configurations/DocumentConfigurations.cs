using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockLedger.Domain;

namespace StockLedger.Persistence.Configurations;

// Columns every document table has (TradeDocument): one place, the same everywhere
internal static class DocumentColumns
{
    public static void Configure<T>(EntityTypeBuilder<T> b) where T : TradeDocument
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Ignore(x => x.Type);
        b.Property(x => x.Number).HasMaxLength(20);
        b.HasIndex(x => x.Number).IsUnique().HasFilter("number IS NOT NULL");
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.ReversalReason).HasMaxLength(TradeDocument.ReasonMaxLength);
        b.Property(x => x.AccessStamp).IsConcurrencyToken();
        b.HasIndex(x => x.DocumentDate);
    }
}

internal sealed class GoodsReceiptConfiguration : IEntityTypeConfiguration<GoodsReceipt>
{
    public void Configure(EntityTypeBuilder<GoodsReceipt> b)
    {
        b.ToTable("goods_receipts");
        DocumentColumns.Configure(b);
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Total).HasPrecision(18, 2);
        b.Property(x => x.PaidTotal).HasPrecision(18, 2);
        b.HasOne<Counterparty>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.ReceiptId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Payments).HasField("_payments").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class GoodsReceiptLineConfiguration : IEntityTypeConfiguration<GoodsReceiptLine>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptLine> b)
    {
        b.ToTable("goods_receipt_lines");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.QuantityBase).HasPrecision(18, 3);
        b.Property(x => x.UnitCost).HasPrecision(18, 4);
        b.Property(x => x.LineTotal).HasPrecision(18, 2);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProductPackaging>().WithMany().HasForeignKey(x => x.PackagingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Lot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class GoodsReceiptPaymentConfiguration : IEntityTypeConfiguration<GoodsReceiptPayment>
{
    public void Configure(EntityTypeBuilder<GoodsReceiptPayment> b)
    {
        b.ToTable("goods_receipt_payments");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public void Configure(EntityTypeBuilder<Sale> b)
    {
        b.ToTable("sales");
        DocumentColumns.Configure(b);
        b.Property(x => x.Total).HasPrecision(18, 2);
        b.Property(x => x.PaidTotal).HasPrecision(18, 2);
        b.Property(x => x.CostTotal).HasPrecision(18, 2);
        b.Property(x => x.BalanceBefore).HasPrecision(18, 2);
        b.Property(x => x.BalanceAfter).HasPrecision(18, 2);
        b.HasOne<Counterparty>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Lines).HasField("_lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Payments).HasField("_payments").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class SaleLineConfiguration : IEntityTypeConfiguration<SaleLine>
{
    public void Configure(EntityTypeBuilder<SaleLine> b)
    {
        b.ToTable("sale_lines", t =>
        {
            t.HasCheckConstraint("ck_sale_lines_quantity_positive", "quantity > 0 AND quantity_base > 0");
            t.HasCheckConstraint("ck_sale_lines_prices_non_negative", "unit_price >= 0 AND list_price >= 0");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Ignore(x => x.PriceChanged);
        b.Property(x => x.Quantity).HasPrecision(18, 3);
        b.Property(x => x.QuantityBase).HasPrecision(18, 3);
        b.Property(x => x.ListPrice).HasPrecision(18, 2);
        b.Property(x => x.UnitPrice).HasPrecision(18, 2);
        b.Property(x => x.LineTotal).HasPrecision(18, 2);
        b.Property(x => x.CostAmount).HasPrecision(18, 2);
        b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ProductPackaging>().WithMany().HasForeignKey(x => x.PackagingId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class SalePaymentConfiguration : IEntityTypeConfiguration<SalePayment>
{
    public void Configure(EntityTypeBuilder<SalePayment> b)
    {
        b.ToTable("sale_payments", t => t.HasCheckConstraint("ck_sale_payments_amount_positive", "amount > 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
    }
}
