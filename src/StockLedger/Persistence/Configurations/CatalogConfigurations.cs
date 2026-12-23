using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockLedger.Domain;

namespace StockLedger.Persistence.Configurations;

// Precision is declared on every money and quantity column: amounts (18,2), quantities and factors (18,3),
// unit costs (18,4). Keys are made by the application (Guid v7).

internal sealed class UnitConfiguration : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> b)
    {
        b.ToTable("units");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).IsRequired().HasMaxLength(Unit.NameMaxLength);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class ProductConfiguration : IEntityTypeConfiguration<Product>
{
    public void Configure(EntityTypeBuilder<Product> b)
    {
        b.ToTable("products", t => t.HasCheckConstraint("ck_products_sale_price_non_negative", "sale_price >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).IsRequired().HasMaxLength(Product.NameMaxLength);
        b.Property(x => x.SalePrice).HasPrecision(18, 2);
        b.HasOne<Unit>().WithMany().HasForeignKey(x => x.BaseUnitId).OnDelete(DeleteBehavior.Restrict);

        b.HasMany(x => x.Packagings).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Packagings).HasField("_packagings").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ProductPackagingConfiguration : IEntityTypeConfiguration<ProductPackaging>
{
    public void Configure(EntityTypeBuilder<ProductPackaging> b)
    {
        b.ToTable("product_packagings", t => t.HasCheckConstraint("ck_product_packagings_factor", "factor > 1"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).IsRequired().HasMaxLength(ProductPackaging.NameMaxLength);
        b.Property(x => x.Factor).HasPrecision(18, 3);
        b.HasIndex(x => new { x.ProductId, x.Name }).IsUnique();
    }
}

internal sealed class CounterpartyConfiguration : IEntityTypeConfiguration<Counterparty>
{
    public void Configure(EntityTypeBuilder<Counterparty> b)
    {
        b.ToTable("counterparties", t => t.HasCheckConstraint("ck_counterparties_role", "is_customer OR is_supplier"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).IsRequired().HasMaxLength(Counterparty.NameMaxLength);
        b.Property(x => x.CreditLimit).HasPrecision(18, 2);
        b.Property(x => x.Balance).HasPrecision(18, 2);
    }
}

internal sealed class MoneyAccountConfiguration : IEntityTypeConfiguration<MoneyAccount>
{
    public const string BalanceCheck = "ck_money_accounts_balance_non_negative";

    public void Configure(EntityTypeBuilder<MoneyAccount> b)
    {
        // Cash cannot go below zero. The balance is changed by one UPDATE, and this CHECK refuses it
        b.ToTable("money_accounts", t => t.HasCheckConstraint(BalanceCheck, "balance >= 0"));
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Name).IsRequired().HasMaxLength(MoneyAccount.NameMaxLength);
        b.Property(x => x.Balance).HasPrecision(18, 2);
    }
}
