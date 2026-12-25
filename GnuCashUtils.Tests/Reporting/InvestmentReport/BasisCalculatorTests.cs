using AwesomeAssertions;
using GnuCashUtils.Reporting.InvestmentReport;

namespace GnuCashUtils.Tests.Reporting.InvestmentReport;

public class BasisCalculatorTests
{
    private static int _tx;

    private static FundSplit Buy(string acct, string date, decimal shares, decimal value,
        LotOrigin origin = LotOrigin.Purchase, string? tx = null) =>
        new(tx ?? $"tx{++_tx:D4}", DateOnly.Parse(date), "buy", acct, shares, value, origin);

    private static FundSplit Sell(string acct, string date, decimal shares, decimal proceeds, string? tx = null) =>
        new(tx ?? $"tx{++_tx:D4}", DateOnly.Parse(date), "sell", acct, -shares, -proceeds, LotOrigin.Purchase);

    [Fact]
    public void BuysBecomeLotsWithTheirCost()
    {
        var r = BasisCalculator.Calculate([
            Buy("A", "2024-01-01", 10, 100),
            Buy("A", "2024-02-01", 10, 120),
        ]);

        r.OpenLots.Should().HaveCount(2);
        r.OpenLots.Sum(l => l.Basis).Should().Be(220);
        r.Sales.Should().BeEmpty();
    }

    [Fact]
    public void SellConsumesOldestLotFirst()
    {
        var r = BasisCalculator.Calculate([
            Buy("A", "2023-01-01", 10, 100),
            Buy("A", "2024-02-01", 10, 200),
            Sell("A", "2024-06-01", 15, 330),
        ]);

        r.Sales.Should().HaveCount(2);
        r.Sales[0].Shares.Should().Be(10);
        r.Sales[0].Basis.Should().Be(100);
        r.Sales[0].Proceeds.Should().Be(220);
        r.Sales[1].Shares.Should().Be(5);
        r.Sales[1].Basis.Should().Be(100);
        r.Sales[1].Proceeds.Should().Be(110);
        r.Sales.Sum(s => s.Gain).Should().Be(330 - 200);

        var left = r.OpenLots.Single();
        left.Shares.Should().Be(5);
        left.Basis.Should().Be(100);
    }

    [Fact]
    public void SellingEverythingLeavesNoLots()
    {
        var r = BasisCalculator.Calculate([
            Buy("A", "2024-01-01", 3.333m, 100),
            Sell("A", "2024-03-01", 3.333m, 110),
        ]);

        r.OpenLots.Should().BeEmpty();
        r.Sales.Single().Gain.Should().Be(10);
    }

    [Fact]
    public void SellingMoreThanHeldWarnsAndTreatsExtraAsZeroBasis()
    {
        var r = BasisCalculator.Calculate([
            Buy("A", "2024-01-01", 10, 100),
            Sell("A", "2024-03-01", 20, 400),
        ]);

        r.Warnings.Should().ContainSingle().Which.Message.Should().Contain("10");
        r.Sales.Sum(s => s.Proceeds).Should().Be(400);
        r.Sales.Sum(s => s.Basis).Should().Be(100);
    }

    [Fact]
    public void AccountsAreMatchedIndependently()
    {
        var r = BasisCalculator.Calculate([
            Buy("A", "2024-01-01", 10, 100),
            Buy("B", "2024-01-01", 10, 500),
            Sell("B", "2024-03-01", 10, 510),
        ]);

        r.Sales.Single().Basis.Should().Be(500);
        r.OpenLots.Single().AccountGuid.Should().Be("A");
    }

    [Fact]
    public void ShareClassConversionCarriesBasisAndDateWithNoGain()
    {
        // B shares converted to Inv shares in a single transaction: fewer/more shares, same dollars
        var r = BasisCalculator.Calculate([
            Buy("B", "2022-01-01", 100, 500),
            Sell("B", "2024-03-05", 100, 520, tx: "conv"),
            Buy("Inv", "2024-03-05", 98, 520, tx: "conv"),
        ]);

        r.Sales.Should().BeEmpty();
        var lot = r.OpenLots.Single();
        lot.AccountGuid.Should().Be("Inv");
        lot.Shares.Should().Be(98);
        lot.Basis.Should().Be(500); // original cost, not the 520 market value
        lot.Acquired.Should().Be(new DateOnly(2022, 1, 1));
        lot.Origin.Should().Be(LotOrigin.Conversion);
    }

    [Fact]
    public void ConversionAcrossSeveralLotsKeepsEachLotsDate()
    {
        var r = BasisCalculator.Calculate([
            Buy("B", "2021-01-01", 50, 250),
            Buy("B", "2023-01-01", 50, 300, LotOrigin.Reinvest),
            Sell("B", "2024-03-05", 100, 600, tx: "conv"),
            Buy("Inv", "2024-03-05", 120, 600, tx: "conv"),
        ]);

        r.OpenLots.Should().HaveCount(2);
        r.OpenLots.Sum(l => l.Shares).Should().Be(120);
        r.OpenLots.Sum(l => l.Basis).Should().Be(550);
        r.OpenLots.Select(l => l.Acquired).Should().BeEquivalentTo([new DateOnly(2021, 1, 1), new DateOnly(2023, 1, 1)]);
    }

    [Fact]
    public void ConvertedLotsCanLaterBeSoldForARealGain()
    {
        var r = BasisCalculator.Calculate([
            Buy("B", "2022-01-01", 100, 500),
            Sell("B", "2024-03-05", 100, 520, tx: "conv"),
            Buy("Inv", "2024-03-05", 100, 520, tx: "conv"),
            Sell("Inv", "2024-09-01", 100, 600),
        ]);

        var sale = r.Sales.Single();
        sale.Gain.Should().Be(100);
        sale.Acquired.Should().Be(new DateOnly(2022, 1, 1), "the acquisition date carries over from the B shares");
    }

    [Fact]
    public void OpeningBalanceLotsAreFlaggedEstimatedEvenAfterConversion()
    {
        var r = BasisCalculator.Calculate([
            Buy("B", "2023-12-31", 100, 500, LotOrigin.OpeningBalance),
            Sell("B", "2024-03-05", 100, 520, tx: "conv"),
            Buy("Inv", "2024-03-05", 100, 520, tx: "conv"),
            Buy("Inv", "2024-04-01", 5, 26),
            Sell("Inv", "2024-09-01", 100, 600),
        ]);

        r.Sales.Single().BasisEstimated.Should().BeTrue();
        r.OpenLots.Single().BasisEstimated.Should().BeFalse();
    }

    [Fact]
    public void SellToAnotherFundWithDifferentValueIsNotATransfer()
    {
        // e.g. a sale in one fund and an unrelated buy in another on the same day with different dollars
        var r = BasisCalculator.Calculate([
            Buy("A", "2023-01-01", 10, 100),
            Sell("A", "2024-03-05", 10, 150, tx: "t"),
            Buy("B", "2024-03-05", 5, 40, tx: "t"),
        ]);

        r.Sales.Single().Gain.Should().Be(50);
    }

    [Fact]
    public void ProcessesTransactionsInDateOrderRegardlessOfInputOrder()
    {
        var r = BasisCalculator.Calculate([
            Sell("A", "2024-06-01", 5, 80),
            Buy("A", "2024-01-01", 10, 100),
        ]);

        r.Warnings.Should().BeEmpty();
        r.Sales.Single().Gain.Should().Be(30);
    }
}
