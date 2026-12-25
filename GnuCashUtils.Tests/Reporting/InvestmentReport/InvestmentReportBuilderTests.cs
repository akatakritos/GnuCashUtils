using AwesomeAssertions;
using GnuCashUtils.Reporting.InvestmentReport;

namespace GnuCashUtils.Tests.Reporting.InvestmentReport;

public class InvestmentReportBuilderTests
{
    private static readonly FundAccount FundX = new("a1", "Fund X", "Assets:Brokerage:Joint:Fund X", "Assets:Brokerage:Joint", "Joint", "FNDX");
    private static readonly DateOnly AsOf = new(2026, 12, 24);

    private static FundSplit Buy(string acct, string date, decimal shares, decimal value, string tx) =>
        new(tx, DateOnly.Parse(date), "buy", acct, shares, value, LotOrigin.Purchase);

    private static FundSplit Payout(string acct, string date, decimal shares, decimal value, string tx) =>
        new(tx, DateOnly.Parse(date), "payout", acct, shares, value, LotOrigin.Reinvest);

    private static FundSplit Sell(string acct, string date, decimal shares, decimal proceeds, string tx) =>
        new(tx, DateOnly.Parse(date), "sell", acct, -shares, -proceeds, LotOrigin.Purchase);

    private static PriceBook Book(params (string Symbol, string Date, decimal Price)[] prices) =>
        new(prices.Select(p => (p.Symbol, new LatestPrice(p.Price, DateOnly.Parse(p.Date)))));

    private static readonly PriceBook Prices = Book(("FNDX", "2026-12-19", 12m));

    [Fact]
    public void ValuesHoldingsAtTheLatestPrice()
    {
        var data = InvestmentReportBuilder.Build([Buy("a1", "2026-12-01", 10, 100, "t1")], [FundX], Prices, null, AsOf);

        var fund = data.Owners.Single().Funds.Single();
        fund.MarketValue.Should().Be(120);
        fund.Paid.Should().Be(100);
    }

    [Fact]
    public void FundWithNoPriceIsValuedAtCostAndNoted()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 100, "t1")], [FundX], PriceBook.Empty, null, AsOf);

        data.Owners.Single().Funds.Single().MarketValue.Should().Be(100);
        data.Notes.Should().Contain(n => n.Contains("FNDX"));
    }

    [Fact]
    public void ReinvestedPayoutsCountAsEarningsNotMoneyPutIn()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 100, "t1"), Payout("a1", "2026-12-02", 1, 12, "t2")],
            [FundX], Prices, null, AsOf);

        var e = data.Earnings.Total;
        e.NetPutIn.Should().Be(100);
        e.Value.Should().Be(132); // 11 shares at $12
        e.Earned.Should().Be(32);
        e.Payouts.Should().Be(12);
        e.PriceChange.Should().Be(20);
        data.Earnings.PayoutsByYear.Single().Year.Should().Be(2026);
    }

    [Fact]
    public void MovingMoneyBetweenFundsDoesNotChangeWhatWasEarned()
    {
        // Sell everything for 150, buy another fund with the same 150: still just 100 put in
        var other = new FundAccount("a3", "Fund Y", "Assets:Brokerage:Joint:Fund Y", "Assets:Brokerage:Joint", "Joint", "FNDY");
        var prices = Book(("FNDY", "2026-12-19", 15m));

        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1"), Sell("a1", "2025-06-01", 10, 150, "t2"), Buy("a3", "2025-06-01", 10, 150, "t3")],
            [FundX, other], prices, null, AsOf);

        data.Earnings.Total.NetPutIn.Should().Be(100);
        data.Earnings.Total.Earned.Should().Be(50);
    }

    [Fact]
    public void PayoutsStayPayoutsAfterAShareClassConversion()
    {
        var other = new FundAccount("a3", "Fund Y", "Assets:Brokerage:Joint:Fund Y", "Assets:Brokerage:Joint", "Joint", "FNDX");
        var data = InvestmentReportBuilder.Build(
            [
                Buy("a1", "2024-01-01", 10, 100, "t1"),
                Payout("a1", "2024-06-01", 1, 12, "t2"),
                Sell("a1", "2025-01-01", 11, 112, "conv"), Buy("a3", "2025-01-01", 11, 112, "conv"),
            ],
            [FundX, other], Prices, null, AsOf);

        data.Earnings.Total.Payouts.Should().Be(12);
        data.Earnings.Total.NetPutIn.Should().Be(100);
    }

    [Fact]
    public void ShowsHowCurrentTheDataIsInsteadOfWarning()
    {
        var data = InvestmentReportBuilder.Build([Buy("a1", "2026-09-30", 10, 100, "t1")], [FundX], Prices, null, AsOf);

        data.FreshnessLabel.Should().Be("Latest entry Sep 30, 2026, latest price Dec 19, 2026.");
        data.Notes.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, "IRA Dividends", LotOrigin.Reinvest)]
    [InlineData(false, "Capital Gains", LotOrigin.Reinvest)]
    [InlineData(false, "IRA Capital Gains", LotOrigin.Reinvest)]
    [InlineData(false, "Blueprint Income", LotOrigin.Purchase)]
    [InlineData(false, null, LotOrigin.Purchase)]
    [InlineData(true, null, LotOrigin.OpeningBalance)]
    public void ClassifiesPayoutsByIncomeAccountName(bool equity, string? income, LotOrigin expected) =>
        ExecuteInvestmentReportHandler.ClassifyOrigin(equity, income).Should().Be(expected);

    private static readonly PriceBook History = Book(
        ("FNDX", "2024-12-31", 11m), ("FNDX", "2025-12-31", 13m), ("FNDX", "2026-12-19", 14m));

    [Fact]
    public void PeriodEarningsStartFromWhatTheHoldingsWereWorthAtTheStart()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1"), Payout("a1", "2025-06-01", 1, 11, "t2")],
            [FundX], History, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        var e = data.Earnings.Total;
        e.Start.Should().Be(110); // 10 shares at the 2024-12-31 price of $11
        e.Value.Should().Be(143); // 11 shares at the 2025-12-31 price of $13
        e.NetPutIn.Should().Be(0);
        e.Payouts.Should().Be(11);
        e.Earned.Should().Be(33);
        e.PriceChange.Should().Be(22);
    }

    [Fact]
    public void MoneyPutInDuringThePeriodIsNotCountedAsEarnings()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1"), Buy("a1", "2025-03-01", 5, 60, "t2")],
            [FundX], History, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        var e = data.Earnings.Total;
        e.NetPutIn.Should().Be(60);
        e.Earned.Should().Be(15 * 13 - 110 - 60);
    }

    [Fact]
    public void ActivityOutsideThePeriodIsIgnoredButHoldingsAreAsOfTheEndDate()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1"), Buy("a1", "2026-02-01", 5, 70, "t2")],
            [FundX], History, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        data.Earnings.Total.NetPutIn.Should().Be(0);
        data.Owners.Single().Funds.Single().Shares.Should().Be(10);
        data.AsOf.Should().Be(new DateOnly(2025, 12, 31));
    }

    [Fact]
    public void AllTimeStillStartsFromNothing()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1")], [FundX], History, null, new DateOnly(2025, 12, 31));

        data.Earnings.Total.Start.Should().Be(0);
        data.Earnings.Total.Earned.Should().Be(30);
    }

    [Fact]
    public void PercentIsOfTheStartingValuePlusMoneyAdded()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1")], [FundX], History, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31));

        // Earned 20 on a starting value of 110
        data.Earnings.Total.FormattedPercent.Should().Be("+18.2%");
    }

    [Fact]
    public void NotesWhenAPriceIsFarOlderThanTheDateItValues()
    {
        var sparse = Book(("FNDX", "2024-01-05", 10m));
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2024-01-01", 10, 100, "t1")], [FundX], sparse, null, new DateOnly(2024, 12, 31));

        data.Notes.Should().Contain(n => n.Contains("FNDX") && n.Contains("a while out of date"));
    }

    [Fact]
    public void ShowsWhatEachBatchOfSharesCostPerShare()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 100, "t1"), Payout("a1", "2026-12-02", 1, 12, "t2")],
            [FundX], Prices, null, AsOf);

        var fund = data.Owners.Single().Funds.Single();
        fund.Lots.Select(l => l.FormattedPaidPerShare).Should().Equal("10.00", "12.00");
        fund.FormattedPaidPerShare.Should().Be("10.1818"); // 112 / 11 shares
    }

    [Fact]
    public void DollarColumnsPutTheDollarSignOnTheLeftAndTheNumberOnTheRight()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 1234.5m, "t1")], [FundX], Prices, null, AsOf);

        var lot = data.Owners.Single().Funds.Single().Lots.Single();
        lot.PaidHtml.Should().Be("<span class=\"acct\"><span class=\"cur\">$</span><span class=\"amt\">1,234.50<span class=\"pad\">)</span></span></span>");
        lot.PaidPerShareHtml.Should().Contain(">123.45<");
        lot.ChangeHtml.Should().Contain(">(1,114.50)<"); // 10 shares at $12 = $120 vs $1,234.50 paid
        data.Earnings.Total.EarnedHtml.Should().Contain(">(1,114.50)<");
    }

    [Fact]
    public void GainsAreShownWithoutASignAndPaddedToAlignWithParenthesizedLosses()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 100, "t1")], [FundX], Prices, null, AsOf);

        data.Owners.Single().Funds.Single().ChangeHtml.Should().Contain(">20.00<span class=\"pad\">)</span>");
    }

    [Fact]
    public void ALossThatRoundsToZeroIsNotShownInParentheses()
    {
        // 10 shares at $12 = $120.00 against $120.001 paid: a -$0.001 change
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 120.001m, "t1")], [FundX], Prices, null, AsOf);

        data.Owners.Single().Funds.Single().ChangeHtml.Should().NotContain("(");
    }

    [Fact]
    public void AnAmountThatRoundsToZeroIsNotColoredAsALoss()
    {
        var data = InvestmentReportBuilder.Build(
            [Buy("a1", "2026-12-01", 10, 120.001m, "t1")], [FundX], Prices, null, AsOf);

        data.Earnings.Total.EarnedClass.Should().BeEmpty();
        data.Owners.Single().Funds.Single().ChangeClass.Should().BeEmpty();
    }
}
