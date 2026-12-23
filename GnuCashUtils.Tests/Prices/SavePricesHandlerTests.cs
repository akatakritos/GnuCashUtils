using AwesomeAssertions;
using Dapper;
using GnuCashUtils.Prices;

namespace GnuCashUtils.Tests.Prices;

public class SavePricesHandlerTests : IDisposable
{
    private const string Usd = "usd-guid";
    private static readonly DateOnly Day = new(2026, 12, 22);
    private readonly TestGnuCashDb _db = new();

    public SavePricesHandlerTests()
    {
        _db.WithCommodity(Usd, "CURRENCY", "USD")
            .WithCommodity("mapax", "MutualFunds", "MAPAX")
            .WithCommodity("mhcax", "MutualFunds", "MHCAX");
    }

    public void Dispose() => _db.Dispose();

    private Task<SavePricesResult> Run(params NewPrice[] prices) =>
        new SavePricesHandler(_db.ConnectionFactory).Handle(new SavePrices(prices), CancellationToken.None);

    private List<PriceRowDto> AllPrices()
    {
        using var c = _db.Open();
        return c.Query<PriceRowDto>("select * from prices order by commodity_guid, date").AsList();
    }

    private class PriceRowDto
    {
        public string Guid { get; set; } = "";
        public string CommodityGuid { get; set; } = "";
        public string CurrencyGuid { get; set; } = "";
        public string Date { get; set; } = "";
        public string Source { get; set; } = "";
        public string Type { get; set; } = "";
        public long ValueNum { get; set; }
        public long ValueDenom { get; set; }
    }

    [Fact]
    public async Task InsertsPriceInGnuCashFormat()
    {
        var result = await Run(new NewPrice("mhcax", Usd, Day, 4.96m));

        result.Should().Be(new SavePricesResult(1, 0));
        var row = AllPrices().Single();
        row.CommodityGuid.Should().Be("mhcax");
        row.CurrencyGuid.Should().Be(Usd);
        row.Date.Should().Be("2026-12-22 10:59:00");
        row.Source.Should().Be(SavePricesHandler.PriceSource);
        row.Type.Should().Be("last");
        (row.ValueNum, row.ValueDenom).Should().Be((124L, 25L));
        row.Guid.Should().MatchRegex("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task SkipsWhenSameDayPriceExists()
    {
        _db.WithPrice("mhcax", Usd, "2026-12-22 10:59:00", 495, 100);

        var result = await Run(
            new NewPrice("mhcax", Usd, Day, 4.96m),
            new NewPrice("mapax", Usd, Day, 29.69m));

        result.Should().Be(new SavePricesResult(1, 1));
        AllPrices().Single(p => p.CommodityGuid == "mhcax").ValueNum.Should().Be(495);
    }

    [Fact]
    public async Task DoesNotSkipPriceFromPreviousDay()
    {
        _db.WithPrice("mhcax", Usd, "2026-12-19 10:59:00", 495, 100);

        var result = await Run(new NewPrice("mhcax", Usd, Day, 4.96m));

        result.Inserted.Should().Be(1);
        AllPrices().Should().HaveCount(2);
    }

    [Fact]
    public async Task RunningTwiceIsIdempotent()
    {
        await Run(new NewPrice("mhcax", Usd, Day, 4.96m));
        var second = await Run(new NewPrice("mhcax", Usd, Day, 4.96m));

        second.Should().Be(new SavePricesResult(0, 1));
        AllPrices().Should().HaveCount(1);
    }

    [Fact]
    public async Task RefusesToWriteWhenGnuCashHasTheFileOpen()
    {
        _db.WithLock();

        var act = () => Run(new NewPrice("mhcax", Usd, Day, 4.96m));

        await act.Should().ThrowAsync<GnuCashFileLockedException>();
        AllPrices().Should().BeEmpty();
    }
}
