using StockLedger.Domain;

namespace StockLedger.Tests;

public class ProductTests
{
    private static Product Tea() => Product.Create(new ProductData("Black tea 100 g", Guid.NewGuid(), SalePrice: 2.10m, TracksExpiry: true));

    [Fact]
    public void A_packaging_converts_what_is_typed_to_the_base_unit()
    {
        var tea = Tea();
        var box = tea.AddPackaging("qutu", 12);

        Assert.Equal(120m, tea.ToBaseQuantity(10m, box.Id));
        Assert.Equal(10m, tea.ToBaseQuantity(10m, null));
    }

    [Fact]
    public void A_quantity_finer_than_three_decimals_is_refused_not_rounded()
    {
        var tea = Tea();
        var bag = tea.AddPackaging("kisə", 1.333m);

        var error = Assert.Throws<DomainException>(() => tea.ToBaseQuantity(1.5m, bag.Id));

        Assert.Equal(TradeErrors.QuantityPrecision, error.Code);
    }

    [Fact]
    public void A_packaging_holds_more_than_one_base_unit()
    {
        Assert.Throws<DomainException>(() => Tea().AddPackaging("qutu", 1));
    }

    [Fact]
    public void A_unit_refuses_a_quantity_finer_than_it_allows()
    {
        var pieces = Unit.Create("ədəd", 0);
        var kilos = Unit.Create("kq", 3);

        Assert.True(pieces.Accepts(12m));
        Assert.False(pieces.Accepts(1.5m));
        Assert.True(kilos.Accepts(12.5m));
    }
}
