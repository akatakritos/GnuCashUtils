using AwesomeAssertions;
using GnuCashUtils.Reporting.CashFlowReport;

namespace GnuCashUtils.Tests.Reporting.CashFlowReport;

public class CashFlowBuilderTests
{
    private static readonly DateOnly From = new(2026, 3, 1);
    private static readonly DateOnly To = new(2026, 3, 31);

    private static AccountFlow Income(string name, decimal amount) => new($"Income:{name}", CashFlowKind.Income, -amount);
    private static AccountFlow Expense(string name, decimal amount) => new($"Expenses:{name}", CashFlowKind.Expense, amount);
    private static AccountFlow Asset(string name, decimal change) => new($"Assets:{name}", CashFlowKind.Asset, change);
    private static AccountFlow Liability(string name, decimal paidDown) => new($"Liabilities:{name}", CashFlowKind.Liability, paidDown);

    private static CashFlowData Build(bool group = true, params AccountFlow[] flows) =>
        CashFlowBuilder.Build(flows, From, To, group);

    private static readonly AccountFlow[] Typical =
    [
        Income("Salary", 5000), Income("Interest", 50),
        Expense("Food:Groceries", 600), Expense("Housing:Rent", 1500),
        Asset("Investments:Brokerage", 2000), Asset("Bank:Savings", 500), Asset("Bank:Checking", 450),
    ];

    private static decimal Into(CashFlowData d, string node) => d.Links.Where(l => l.Target == node).Sum(l => l.Value);
    private static decimal OutOf(CashFlowData d, string node) => d.Links.Where(l => l.Source == node).Sum(l => l.Value);
    private static string IdOf(CashFlowData d, string label) => d.Nodes.Single(n => n.Label == label).Id;

    [Fact]
    public void SummarisesIncomeExpensesAndWhatIsLeft()
    {
        var data = Build(true, Typical);

        data.Income.Should().Be(5050);
        data.Expenses.Should().Be(2100);
        data.LeftOver.Should().Be(2950);
        data.SavingsRate.Should().BeApproximately(0.5842m, 0.0001m);
    }

    [Fact]
    public void EverythingFlowsThroughOneIncomeNode()
    {
        var data = Build(true, Typical);

        var hub = IdOf(data, "Income");
        Into(data, hub).Should().Be(5050);
        OutOf(data, hub).Should().Be(5050);
        data.MoneyIn.Should().Be(5050);
    }

    [Fact]
    public void IncomeIsSplitBetweenExpensesAndSavingsAndInvestments()
    {
        var data = Build(true, Typical);

        OutOf(data, IdOf(data, "Income")).Should().Be(5050);
        Into(data, IdOf(data, "Expenses")).Should().Be(2100);
        Into(data, IdOf(data, "Savings & investments")).Should().Be(2950);
    }

    [Fact]
    public void EachGroupSpreadsOutToItsAccountsWithTheTopLevelAccountDropped()
    {
        var data = Build(true, Typical);

        var expenses = IdOf(data, "Expenses");
        data.Links.Where(l => l.Source == expenses)
            .ToDictionary(l => data.Nodes.Single(n => n.Id == l.Target).Label, l => l.Value)
            .Should().Equal(new Dictionary<string, decimal> { ["Food"] = 600, ["Housing"] = 1500 });
    }

    [Fact]
    public void WithoutGroupingEachAccountGetsItsOwnNode()
    {
        var data = Build(false, Typical);

        data.Nodes.Select(n => n.Label).Should().Contain(["Food:Groceries", "Housing:Rent", "Investments:Brokerage", "Bank:Savings"]);
    }

    [Fact]
    public void SubAccountsAreCombinedWhenGrouping()
    {
        var data = Build(true,
            Income("Salary", 1000),
            Expense("Food:Groceries", 300), Expense("Food:Restaurants", 200), Asset("Bank:Checking", 500));

        data.Nodes.Count(n => n.Label == "Food").Should().Be(1);
        Into(data, IdOf(data, "Food")).Should().Be(500);
    }

    [Fact]
    public void AccountsThatGrewAreSavingsAndThoseThatShrankAreWithdrawals()
    {
        var data = Build(true,
            Income("Salary", 3000), Expense("Housing", 2000),
            Asset("Investments:Brokerage", 2000), Asset("Bank:Checking", -1000));

        data.Sources.Select(s => s.Label).Should().Contain("Bank (withdrawn)");
        data.Nodes.Should().Contain(n => n.Label == "Money in", "some of the money came from savings, so it is not only income");
        data.MoneyIn.Should().Be(4000);
        Into(data, IdOf(data, "Savings & investments")).Should().Be(2000);
    }

    [Fact]
    public void PayingDownDebtIsADestinationAndBorrowingIsASource()
    {
        var paid = Build(true, Income("Salary", 1000), Liability("Credit Card", 300), Asset("Bank:Checking", 700));
        var borrowed = Build(true, Income("Salary", 1000), Expense("Food", 1300), Liability("Credit Card", -300));

        Into(paid, IdOf(paid, "Debt paydown")).Should().Be(300);
        paid.Destinations.Select(d => d.Label).Should().Contain("Credit Card (paid down)");
        borrowed.Sources.Should().Contain(s => s.Label == "Credit Card (borrowed)" && s.Amount == 300);
    }

    [Fact]
    public void RefundsBeatingSpendingBecomeMoneyIn()
    {
        var data = Build(true, Income("Salary", 1000), Expense("Shopping", -50), Asset("Bank", 1050));

        data.Sources.Should().Contain(s => s.Label == "Shopping (refunds)" && s.Amount == 50);
        data.Expenses.Should().Be(-50);
    }

    [Fact]
    public void LeavingOutAccountsShowsTheGapSoTheDiagramBalances()
    {
        // Income of 1000 but only 400 of it accounted for
        var data = Build(true, Income("Salary", 1000), Expense("Food", 400));

        data.Destinations.Should().Contain(d => d.Label == CashFlowBuilder.OtherLabel && d.Amount == 600);
        Into(data, IdOf(data, CashFlowBuilder.OtherLabel)).Should().Be(600);
    }

    [Fact]
    public void MoreGoingOutThanInIsShownAsMoneyFromOtherAccounts()
    {
        var data = Build(true, Income("Salary", 400), Expense("Food", 1000));

        data.Sources.Should().Contain(s => s.Label == CashFlowBuilder.OtherLabel && s.Amount == 600);
    }

    [Fact]
    public void EveryNodeThatMoneyEntersAlsoPassesItOn()
    {
        var data = Build(true, Typical);

        foreach (var node in data.Nodes.Where(n => Into(data, n.Id) > 0 && OutOf(data, n.Id) > 0))
            Into(data, node.Id).Should().Be(OutOf(data, node.Id), $"{node.Label} should balance");
    }

    [Fact]
    public void AccountsThatNetToZeroAreLeftOut()
    {
        var data = Build(true, Income("Salary", 1000), Expense("Food", 1000), Asset("Bank:Checking", 0));

        data.Nodes.Should().NotContain(n => n.Label == "Bank");
    }

    [Fact]
    public void NothingMovingGivesAnEmptyDiagram()
    {
        var data = Build(true);

        data.IsEmpty.Should().BeTrue();
        data.Nodes.Should().BeEmpty();
        data.SavingsRate.Should().BeNull();
    }

    [Fact]
    public void SavingsRateIsNegativeWhenSpendingBeatsIncome()
    {
        var data = Build(true, Income("Salary", 1000), Expense("Food", 1500), Asset("Bank", -500));

        data.SavingsRate.Should().Be(-0.5m);
    }
}
