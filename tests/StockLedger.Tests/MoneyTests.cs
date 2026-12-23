using StockLedger.Domain;

namespace StockLedger.Tests;

public class MoneyTests
{
    [Theory]
    [InlineData("0.125", "0.13")]
    [InlineData("0.135", "0.14")]
    [InlineData("-0.125", "-0.13")]
    [InlineData("0.124", "0.12")]
    public void Amounts_round_half_away_from_zero(string amount, string rounded)
    {
        Assert.Equal(decimal.Parse(rounded, System.Globalization.CultureInfo.InvariantCulture),
            Money.Round(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void A_line_total_is_rounded_once_at_line_level()
    {
        Assert.Equal(1.00m, Money.LineTotal(3m, 0.3333m));
        Assert.Equal(147.00m, Money.LineTotal(70m, 2.10m));
    }

    [Fact]
    public void A_value_is_checked_for_the_decimals_it_needs()
    {
        Assert.True(Money.HasAtMostDecimals(12.50m, Money.AmountDecimals));
        Assert.False(Money.HasAtMostDecimals(12.505m, Money.AmountDecimals));
        Assert.True(Money.HasAtMostDecimals(1.000m, 0));
        Assert.False(Money.HasAtMostDecimals(1.5m, 0));
    }
}
