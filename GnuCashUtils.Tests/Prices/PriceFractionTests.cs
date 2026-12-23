using AwesomeAssertions;
using GnuCashUtils.Prices;

namespace GnuCashUtils.Tests.Prices;

public class PriceFractionTests
{
    [Theory]
    [InlineData("4.96", 124, 25)]
    [InlineData("18.33", 1833, 100)]
    [InlineData("77", 77, 1)]
    [InlineData("0.5", 1, 2)]
    [InlineData("29.6875", 475, 16)]
    [InlineData("0", 0, 1)]
    public void FromDecimalReducesFraction(string value, long num, long denom)
    {
        PriceFraction.FromDecimal(decimal.Parse(value)).Should().Be((num, denom));
    }

    [Fact]
    public void FromDecimalRoundTrips()
    {
        var (num, denom) = PriceFraction.FromDecimal(16.8123m);
        PriceFraction.ToDecimal(num, denom).Should().Be(16.8123m);
    }

    [Fact]
    public void ToGnuCashDateUsesNeutralTime()
    {
        PriceFraction.ToGnuCashDate(new DateOnly(2026, 12, 19)).Should().Be("2026-12-19 10:59:00");
    }

    [Fact]
    public void NeutralTimeRoundTripsToSameDay()
    {
        var date = new DateOnly(2026, 12, 19);
        PriceFraction.FromGnuCashDate(PriceFraction.ToGnuCashDate(date)).Should().Be(date);
    }

    [Fact]
    public void LocalDayRangeContainsNeutralTime()
    {
        var date = new DateOnly(2026, 12, 19);
        var (start, end) = PriceFraction.LocalDayRange(date);
        var neutral = PriceFraction.ToGnuCashDate(date);

        string.CompareOrdinal(neutral, start).Should().BeGreaterThanOrEqualTo(0);
        string.CompareOrdinal(neutral, end).Should().BeLessThan(0);
    }
}
