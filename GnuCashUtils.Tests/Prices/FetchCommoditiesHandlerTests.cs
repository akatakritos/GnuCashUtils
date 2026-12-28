using AwesomeAssertions;
using GnuCashUtils.Prices;

namespace GnuCashUtils.Tests.Prices;

public class FetchCommoditiesHandlerTests : IDisposable
{
    private const string Usd = "usd-guid";
    private readonly TestGnuCashDb _db = new();

    public FetchCommoditiesHandlerTests()
    {
        _db.WithCommodity(Usd, "CURRENCY", "USD", "US Dollar")
            .WithCommodity("tmpl", "template", "template")
            .WithCommodity("mapax", "MutualFunds", "MAPAX", "WMC Value Fund A")
            .WithCommodity("mhcax", "MutualFunds", "MHCAX", "High Yield Corp Bond A")
            .WithAccount("acct-mapax", "mapax")
            .WithAccount("acct-mhcax-1", "mhcax")
            .WithAccount("acct-mhcax-2", "mhcax");
    }

    public void Dispose() => _db.Dispose();

    private Task<List<CommodityPriceInfo>> Run() =>
        new FetchCommoditiesHandler(_db.ConnectionFactory).Handle(new FetchCommodities(), CancellationToken.None);

    [Fact]
    public async Task ExcludesCurrenciesAndTemplates()
    {
        var result = await Run();

        result.Select(r => r.Symbol).Should().Equal("MAPAX", "MHCAX");
    }

    [Fact]
    public async Task SumsSharesAcrossAccountsAndDenominators()
    {
        _db.WithSplit("acct-mhcax-1", 1000_500, 1000) // 1000.5
            .WithSplit("acct-mhcax-2", 25, 100) // 0.25
            .WithSplit("acct-mhcax-2", -1, 4); // -0.25

        var result = await Run();

        result.Single(r => r.Symbol == "MHCAX").Shares.Should().Be(1000.5m);
        result.Single(r => r.Symbol == "MAPAX").Shares.Should().Be(0m);
    }

    [Fact]
    public async Task ReturnsMostRecentPrice()
    {
        _db.WithPrice("mhcax", Usd, "2026-12-01 10:59:00", 490, 100)
            .WithPrice("mhcax", Usd, "2026-12-19 10:59:00", 124, 25)
            .WithPrice("mhcax", Usd, "2026-11-01 10:59:00", 480, 100);

        var result = await Run();

        var mhcax = result.Single(r => r.Symbol == "MHCAX");
        mhcax.LastPrice.Should().Be(4.96m);
        mhcax.LastPriceDate.Should().Be(new DateOnly(2026, 12, 19));
        mhcax.CurrencyGuid.Should().Be(Usd);
    }

    [Fact]
    public async Task CommodityWithoutPricesGetsNullPriceAndDefaultCurrency()
    {
        var result = await Run();

        var mapax = result.Single(r => r.Symbol == "MAPAX");
        mapax.LastPrice.Should().BeNull();
        mapax.LastPriceDate.Should().BeNull();
        mapax.CurrencyGuid.Should().Be(Usd);
    }

    [Fact]
    public async Task ReadsQuoteFlag()
    {
        _db.WithCommodity("trust", "FUND", "TRUST401K", "Collective Trust", quoteFlag: false);

        var result = await Run();

        result.Single(r => r.Symbol == "TRUST401K").QuoteEnabled.Should().BeFalse();
        result.Single(r => r.Symbol == "MAPAX").QuoteEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task UsesFullNameAsName()
    {
        var result = await Run();

        result.Single(r => r.Symbol == "MAPAX").Name.Should().Be("WMC Value Fund A");
    }
}
