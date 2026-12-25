using AwesomeAssertions;
using GnuCashUtils.Reporting.InvestmentReport;
using GnuCashUtils.Reporting.ValueOverTime;

namespace GnuCashUtils.Tests.Reporting.ValueOverTime;

public class ValueOverTimeBuilderTests
{
    private static readonly FundAccount SepFund = new("a1", "Fund X", "Assets:NY Life:Matt SEP:Fund X", "Assets:NY Life:Matt SEP", "Matt SEP", "FNDX");
    private static readonly FundAccount IraFund1 = new("a2", "Fund X", "Assets:NY Life:Matt IRA:Fund X", "Assets:NY Life:Matt IRA", "Matt IRA", "FNDX");
    private static readonly FundAccount IraFund2 = new("a3", "Fund Y", "Assets:NY Life:Matt IRA:Fund Y", "Assets:NY Life:Matt IRA", "Matt IRA", "FNDY");

    private static PriceBook Book(params (string Symbol, string Date, decimal Price)[] p) =>
        new(p.Select(x => (x.Symbol, new LatestPrice(x.Price, DateOnly.Parse(x.Date)))));

    private static FundSplit Buy(string acct, string date, decimal shares, decimal value, string tx, LotOrigin origin = LotOrigin.Purchase) =>
        new(tx, DateOnly.Parse(date), "buy", acct, shares, value, origin);

    [Fact]
    public void ValuesEachAccountAtTheLatestPriceOnOrBeforeEachDate()
    {
        var data = ValueOverTimeBuilder.Build(
            [Buy("a1", "2024-01-15", 10, 100, "t1")], [SepFund],
            Book(("FNDX", "2024-01-10", 10m), ("FNDX", "2024-02-20", 12m)),
            new DateOnly(2024, 1, 1), new DateOnly(2024, 3, 15));

        data.Points.Single(p => p.Date == new DateOnly(2024, 1, 31)).Total.Should().Be(100);
        data.Points.Single(p => p.Date == new DateOnly(2024, 2, 29)).Total.Should().Be(120);
        data.Points[0].Total.Should().Be(0, "nothing was held yet on the first day");
    }

    [Fact]
    public void FundsUnderTheSameTopLevelAccountAreCombined()
    {
        var data = ValueOverTimeBuilder.Build(
            [Buy("a2", "2024-01-02", 10, 100, "t1"), Buy("a3", "2024-01-02", 5, 100, "t2"), Buy("a1", "2024-01-02", 1, 10, "t3")],
            [SepFund, IraFund1, IraFund2], Book(("FNDX", "2024-01-02", 10m), ("FNDY", "2024-01-02", 20m)),
            new DateOnly(2024, 1, 2), new DateOnly(2024, 1, 31));

        var last = data.Points[^1];
        last.ByOwner["Matt IRA"].Should().Be(200); // 10 x 10 + 5 x 20
        last.ByOwner["Matt SEP"].Should().Be(10);
        data.Owners.Should().Equal("Matt IRA", "Matt SEP"); // largest first
    }

    [Fact]
    public void MoneyPutInIsCumulativeAndExcludesReinvestedPayouts()
    {
        var data = ValueOverTimeBuilder.Build(
            [Buy("a1", "2024-01-05", 10, 100, "t1"), Buy("a1", "2024-02-10", 1, 11, "t2", LotOrigin.Reinvest), Buy("a1", "2024-03-05", 5, 60, "t3")],
            [SepFund], Book(("FNDX", "2024-01-01", 10m)), new DateOnly(2024, 1, 1), new DateOnly(2024, 3, 31));

        data.Points.Single(p => p.Date == new DateOnly(2024, 1, 31)).NetPutIn.Should().Be(100);
        data.Points.Single(p => p.Date == new DateOnly(2024, 2, 29)).NetPutIn.Should().Be(100);
        data.Points[^1].NetPutIn.Should().Be(160);
    }

    [Fact]
    public void ConvertingBetweenFundsDoesNotMoveMoneyPutIn()
    {
        var other = new FundAccount("a3", "Fund Y", "Assets:NY Life:Matt SEP:Fund Y", "Assets:NY Life:Matt SEP", "Matt SEP", "FNDY");
        var data = ValueOverTimeBuilder.Build(
            [Buy("a1", "2024-01-05", 10, 100, "t1"),
             new FundSplit("conv", new DateOnly(2024, 2, 5), "conv", "a1", -10, -110, LotOrigin.Purchase),
             Buy("a3", "2024-02-05", 11, 110, "conv")],
            [SepFund, other], Book(("FNDX", "2024-01-01", 10m), ("FNDY", "2024-01-01", 10m)),
            new DateOnly(2024, 1, 1), new DateOnly(2024, 3, 31));

        data.Points[^1].NetPutIn.Should().Be(100);
        data.Points[^1].Total.Should().Be(110);
    }

    [Fact]
    public void DefaultsTheStartToTheFirstEntry()
    {
        var data = ValueOverTimeBuilder.Build([Buy("a1", "2023-12-31", 10, 100, "t1")], [SepFund],
            Book(("FNDX", "2023-12-31", 10m)), null, new DateOnly(2024, 2, 15));

        data.From.Should().Be(new DateOnly(2023, 12, 31));
    }

    [Fact]
    public void FallsBackToThePurchasePriceBeforeAnyPriceExistsAndSaysSo()
    {
        var data = ValueOverTimeBuilder.Build([Buy("a1", "2024-01-05", 10, 100, "t1")], [SepFund],
            Book(("FNDX", "2024-06-01", 20m)), new DateOnly(2024, 1, 1), new DateOnly(2024, 3, 31));

        data.Points[^1].Total.Should().Be(100);
        data.Notes.Should().Contain(n => n.Contains("FNDX"));
    }

    [Fact]
    public void SamplesMonthEndsAndAlwaysIncludesBothEnds()
    {
        var dates = ValueOverTimeBuilder.SampleDates(new DateOnly(2024, 1, 15), new DateOnly(2024, 4, 10));

        dates.Should().Equal(new DateOnly(2024, 1, 15), new DateOnly(2024, 1, 31), new DateOnly(2024, 2, 29),
            new DateOnly(2024, 3, 31), new DateOnly(2024, 4, 10));
    }

    [Fact]
    public void UsesQuarterEndsForRangesOverFiveYears()
    {
        var dates = ValueOverTimeBuilder.SampleDates(new DateOnly(2015, 1, 1), new DateOnly(2024, 1, 1));

        dates.Should().Contain(new DateOnly(2015, 3, 31)).And.NotContain(new DateOnly(2015, 2, 28));
    }

    [Fact]
    public void AToDateBeforeFromStillProducesASinglePoint()
    {
        var dates = ValueOverTimeBuilder.SampleDates(new DateOnly(2024, 5, 1), new DateOnly(2024, 5, 1));

        dates.Should().Equal(new DateOnly(2024, 5, 1));
    }

    [Fact]
    public void ChartDataListsOwnersWithColorsAndEachPointsValues()
    {
        var data = ValueOverTimeBuilder.Build(
            [Buy("a2", "2024-01-02", 10, 100, "t1"), Buy("a1", "2024-01-02", 1, 10, "t3")],
            [SepFund, IraFund1], Book(("FNDX", "2024-01-02", 10m)), new DateOnly(2024, 1, 2), new DateOnly(2024, 3, 31));

        var json = System.Text.Json.JsonDocument.Parse(ValueOverTimePage.ChartData(data)).RootElement;

        json.GetProperty("owners").EnumerateArray().Select(o => o.GetProperty("name").GetString())
            .Should().Equal("Matt IRA", "Matt SEP");
        json.GetProperty("owners")[0].GetProperty("color").GetString().Should().StartWith("#");
        var last = json.GetProperty("points").EnumerateArray().Last();
        last.GetProperty("date").GetString().Should().Be("2024-03-31");
        last.GetProperty("values").GetProperty("Matt IRA").GetDecimal().Should().Be(100);
        last.GetProperty("total").GetDecimal().Should().Be(110);
        last.GetProperty("putIn").GetDecimal().Should().Be(110);
    }

    [Fact]
    public void ChartDataCannotBreakOutOfTheScriptTag()
    {
        var evil = new FundAccount("a9", "F", "Assets:</script><b>:F", "Assets:</script><b>", "</script><b>", "FNDX");
        var data = ValueOverTimeBuilder.Build([Buy("a9", "2024-01-02", 10, 100, "t1")], [evil],
            Book(("FNDX", "2024-01-02", 10m)), new DateOnly(2024, 1, 2), new DateOnly(2024, 1, 31));

        ValueOverTimePage.ChartData(data).Should().NotContain("</script>").And.NotContain("<b>");
    }
}
