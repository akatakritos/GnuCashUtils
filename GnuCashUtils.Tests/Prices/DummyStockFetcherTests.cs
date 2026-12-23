using AwesomeAssertions;
using GnuCashUtils.Prices;
using Microsoft.Extensions.Time.Testing;

namespace GnuCashUtils.Tests.Prices;

public class DummyStockFetcherTests
{
    private static DummyStockFetcher Build(DateTimeOffset now) =>
        new(new FakeTimeProvider(now), TimeSpan.Zero);

    [Fact]
    public async Task ReturnsAQuoteForEverySymbol()
    {
        var fetcher = Build(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

        var quotes = await fetcher.GetLatestQuotes(["MAPAX", "MHCAX"], CancellationToken.None);

        quotes.Select(q => q.Symbol).Should().Equal("MAPAX", "MHCAX");
        quotes.Should().OnlyContain(q => q.Price >= 4m && q.Price < 102m);
    }

    [Fact]
    public async Task PricesAreDeterministic()
    {
        var now = new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

        var first = await Build(now).GetLatestQuotes(["MAPAX"], CancellationToken.None);
        var second = await Build(now).GetLatestQuotes(["MAPAX"], CancellationToken.None);

        first.Should().Equal(second);
    }

    [Theory]
    [InlineData("2026-12-19", "2026-12-18")] // Saturday -> Friday
    [InlineData("2026-12-20", "2026-12-18")] // Sunday -> Friday
    [InlineData("2026-12-22", "2026-12-22")] // Tuesday
    public void LastTradingDaySkipsWeekends(string today, string expected)
    {
        DummyStockFetcher.LastTradingDay(DateOnly.Parse(today)).Should().Be(DateOnly.Parse(expected));
    }
}
