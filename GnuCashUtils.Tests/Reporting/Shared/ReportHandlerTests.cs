using AwesomeAssertions;
using GnuCashUtils.Reporting.CashFlowReport;
using GnuCashUtils.Reporting.ExpensesReport;
using GnuCashUtils.Reporting.Shared;

namespace GnuCashUtils.Tests.Reporting.Shared;

/// <summary>The SQL behind the expense and cash flow reports, against a real SQLite file.</summary>
public class ReportHandlerTests : IDisposable
{
    private readonly TestGnuCashDb _db = new();

    public ReportHandlerTests()
    {
        _db.WithRootAccount()
            .WithAccount("exp", "usd", "Expenses", "EXPENSE", "root", placeholder: true)
            .WithAccount("groceries", "usd", "Groceries", "EXPENSE", "exp")
            .WithAccount("rent", "usd", "Rent", "EXPENSE", "exp")
            .WithAccount("inc", "usd", "Income", "INCOME", "root", placeholder: true)
            .WithAccount("salary", "usd", "Salary", "INCOME", "inc")
            .WithAccount("bank", "usd", "Checking", "BANK", "root")
            .WithAccount("fund", "vfiax", "Index Fund", "MUTUAL", "root")
            .WithAccount("equity", "usd", "Opening Balances", "EQUITY", "root")

            // March: pay day, groceries, rent, a fund purchase
            .WithTransaction("pay", "2026-03-01 10:59:00", "Pay")
            .WithValueSplit("pay", "bank", 500_000, 100).WithValueSplit("pay", "salary", -500_000, 100)
            .WithTransaction("food", "2026-03-05 10:59:00", "Groceries")
            .WithValueSplit("food", "groceries", 12_050, 100).WithValueSplit("food", "bank", -12_050, 100)
            .WithTransaction("rent", "2026-03-31 23:30:00", "Rent") // the last evening still counts
            .WithValueSplit("rent", "rent", 150_000, 100).WithValueSplit("rent", "bank", -150_000, 100)
            .WithTransaction("buy", "2026-03-15 10:59:00", "Buy fund")
            .WithValueSplit("buy", "fund", 200_000, 100).WithValueSplit("buy", "bank", -200_000, 100)

            // February, the month before
            .WithTransaction("feb", "2026-02-10 10:59:00", "Groceries")
            .WithValueSplit("feb", "groceries", 8_000, 100).WithValueSplit("feb", "bank", -8_000, 100)

            // April 1st, just outside March
            .WithTransaction("apr", "2026-04-01 00:00:00", "Groceries")
            .WithValueSplit("apr", "groceries", 99_900, 100).WithValueSplit("apr", "bank", -99_900, 100);
    }

    public void Dispose() => _db.Dispose();

    private static readonly DateOnly MarchFirst = new(2026, 3, 1);
    private static readonly DateOnly MarchLast = new(2026, 3, 31);

    [Fact]
    public void ListsAccountsOfTheRequestedTypesWithFullNamesAndWithoutPlaceholders()
    {
        var accounts = FetchReportAccountsHandler.Load(_db.ConnectionFactory, ["EXPENSE", "INCOME"]);

        accounts.Select(a => a.FullName).Should().Equal("Expenses:Groceries", "Expenses:Rent", "Income:Salary");
        accounts.Single(a => a.FullName == "Income:Salary").AccountType.Should().Be("INCOME");
    }

    [Fact]
    public void AskingForNoTypesGivesNoAccounts()
    {
        FetchReportAccountsHandler.Load(_db.ConnectionFactory, []).Should().BeEmpty();
    }

    [Fact]
    public void ExpenseSplitsCoverThePeriodAndThePeriodBeforeOnTheChosenAccountsOnly()
    {
        var request = new ExecuteExpensesReport(MarchFirst, MarchLast, ["groceries", "rent"]);

        var splits = ExecuteExpensesReportHandler.Load(_db.ConnectionFactory, request);

        splits.Should().BeEquivalentTo(new[]
        {
            new ExpenseSplit(new DateOnly(2026, 3, 5), "Expenses:Groceries", 120.50m),
            new ExpenseSplit(new DateOnly(2026, 3, 31), "Expenses:Rent", 1500m),
            new ExpenseSplit(new DateOnly(2026, 2, 10), "Expenses:Groceries", 80m),
        });
    }

    [Fact]
    public void ExpenseSplitsLeaveOutTheComparisonPeriodWhenNotComparing()
    {
        var request = new ExecuteExpensesReport(MarchFirst, MarchLast, ["groceries", "rent"], CompareMode.None);

        ExecuteExpensesReportHandler.Load(_db.ConnectionFactory, request).Should().HaveCount(2);
    }

    [Fact]
    public void ExpenseSplitsOnlyIncludeTheAccountsChosen()
    {
        var request = new ExecuteExpensesReport(MarchFirst, MarchLast, ["rent"]);

        ExecuteExpensesReportHandler.Load(_db.ConnectionFactory, request)
            .Should().ContainSingle().Which.Account.Should().Be("Expenses:Rent");
    }

    [Fact]
    public void AnAccountThatIsNotAnExpenseIsIgnoredEvenIfAsked()
    {
        var request = new ExecuteExpensesReport(MarchFirst, MarchLast, ["bank"]);

        ExecuteExpensesReportHandler.Load(_db.ConnectionFactory, request).Should().BeEmpty();
    }

    [Fact]
    public void NoAccountsChosenGivesNoSplits()
    {
        var request = new ExecuteExpensesReport(MarchFirst, MarchLast, []);

        ExecuteExpensesReportHandler.Load(_db.ConnectionFactory, request).Should().BeEmpty();
    }

    [Fact]
    public async Task TheExpensesReportTotalsAndCompares()
    {
        var handler = new ExecuteExpensesReportHandler(_db.ConnectionFactory);

        var data = await handler.Handle(
            new ExecuteExpensesReport(MarchFirst, MarchLast, ["groceries", "rent"], Open: false), CancellationToken.None);

        data.Total.Should().Be(1620.50m);
        data.PreviousTotal.Should().Be(80m);
        data.Categories.Select(c => c.Name).Should().Equal("Rent", "Groceries");
    }

    [Fact]
    public void CashFlowNetsEachAccountOverThePeriod()
    {
        var request = new ExecuteCashFlowReport(MarchFirst, MarchLast,
            ["groceries", "rent", "salary", "bank", "fund", "equity"]);

        var flows = ExecuteCashFlowReportHandler.Load(_db.ConnectionFactory, request);

        flows.Should().BeEquivalentTo(new[]
        {
            new AccountFlow("Income:Salary", CashFlowKind.Income, -5000m),
            new AccountFlow("Expenses:Groceries", CashFlowKind.Expense, 120.50m),
            new AccountFlow("Expenses:Rent", CashFlowKind.Expense, 1500m),
            new AccountFlow("Checking", CashFlowKind.Asset, 5000m - 120.50m - 1500m - 2000m),
            new AccountFlow("Index Fund", CashFlowKind.Asset, 2000m),
        });
    }

    [Fact]
    public async Task TheCashFlowBalancesWhenEveryAccountIsIncluded()
    {
        var handler = new ExecuteCashFlowReportHandler(_db.ConnectionFactory);

        var data = await handler.Handle(
            new ExecuteCashFlowReport(MarchFirst, MarchLast, ["groceries", "rent", "salary", "bank", "fund"], Open: false),
            CancellationToken.None);

        data.Income.Should().Be(5000m);
        data.Expenses.Should().Be(1620.50m);
        data.Destinations.Should().NotContain(d => d.Label == CashFlowBuilder.OtherLabel);
        data.Sources.Should().NotContain(s => s.Label == CashFlowBuilder.OtherLabel);
    }

    /// <summary>March pays February's $300 bill from checking, and charges only $100 of groceries.</summary>
    private void AddCreditCard() => _db
        .WithAccount("card", "usd", "Card", "CREDIT", "root")
        .WithAccount("savings", "usd", "Savings", "BANK", "root")
        .WithTransaction("small", "2026-01-05 10:59:00", "Card payment from savings")
        .WithValueSplit("small", "card", 1_000, 100).WithValueSplit("small", "savings", -1_000, 100)
        .WithTransaction("bill", "2026-03-10 10:59:00", "Card payment")
        .WithValueSplit("bill", "card", 30_000, 100).WithValueSplit("bill", "bank", -30_000, 100)
        .WithTransaction("charge", "2026-03-12 10:59:00", "Groceries")
        .WithValueSplit("charge", "groceries", 10_000, 100).WithValueSplit("charge", "card", -10_000, 100);

    [Fact]
    public async Task CardsPaidInFullCountAsPartOfTheAccountThatPaysThem()
    {
        AddCreditCard();
        var request = new ExecuteCashFlowReport(MarchFirst, MarchLast,
            ["groceries", "rent", "salary", "bank", "savings", "fund", "card"], Open: false);

        ExecuteCashFlowReportHandler.Load(_db.ConnectionFactory, request)
            // The $300 payment drops out and only the $100 charge is left
            .Should().ContainSingle(f => f.Account == "Checking").Which.Value.Should().Be(1379.50m - 100m);

        var data = await new ExecuteCashFlowReportHandler(_db.ConnectionFactory).Handle(request, CancellationToken.None);
        data.Expenses.Should().Be(1720.50m);
        data.Destinations.Should().NotContain(d => d.Group == FlowGroup.Debt || d.Group == FlowGroup.Other);
        data.Sources.Should().OnlyContain(s => s.Kind == "income");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void CardsStayDebtWhenAskedOrWhenTheirPayerIsLeftOut(bool cardsPaidInFull, bool includeBank)
    {
        AddCreditCard();
        string[] guids = includeBank ? ["groceries", "card", "bank"] : ["groceries", "card"];

        ExecuteCashFlowReportHandler.Load(_db.ConnectionFactory,
                new ExecuteCashFlowReport(MarchFirst, MarchLast, guids, CardsPaidInFull: cardsPaidInFull))
            .Should().Contain(new AccountFlow("Card", CashFlowKind.Liability, 200m));
    }

    [Fact]
    public async Task LeavingOutTheBankAccountShowsTheGap()
    {
        var handler = new ExecuteCashFlowReportHandler(_db.ConnectionFactory);

        var data = await handler.Handle(
            new ExecuteCashFlowReport(MarchFirst, MarchLast, ["groceries", "rent", "salary", "fund"], Open: false),
            CancellationToken.None);

        // 5000 in, 1620.50 spent and 2000 invested: 1379.50 is not accounted for
        data.Destinations.Should().Contain(d => d.Label == CashFlowBuilder.OtherLabel && d.Amount == 1379.50m);
    }

    [Fact]
    public async Task ThePageRendersFromTheTemplatesWithNothingBrokenOrUnescaped()
    {
        var expenses = await new ExecuteExpensesReportHandler(_db.ConnectionFactory).Handle(
            new ExecuteExpensesReport(MarchFirst, MarchLast, ["groceries", "rent"], Open: false), CancellationToken.None);
        var cashFlow = await new ExecuteCashFlowReportHandler(_db.ConnectionFactory).Handle(
            new ExecuteCashFlowReport(MarchFirst, MarchLast, ["groceries", "rent", "salary", "bank", "fund"], Open: false), CancellationToken.None);

        var expensesHtml = HtmlReport.Render("ExpensesReportTemplate.html.hbs", ExpensesReportPage.From(expenses));
        var cashFlowHtml = HtmlReport.Render("CashFlowReportTemplate.html.hbs", CashFlowReportPage.From(cashFlow));

        // Saved for looking at in a browser: GNUCASHUTILS_REPORT_DUMP=/some/dir
        if (Environment.GetEnvironmentVariable("GNUCASHUTILS_REPORT_DUMP") is { Length: > 0 } dir)
        {
            File.WriteAllText(Path.Combine(dir, "expenses.html"), expensesHtml);
            File.WriteAllText(Path.Combine(dir, "cashflow.html"), cashFlowHtml);
        }

        expensesHtml.Should().Contain("March 2026").And.Contain("compared with February 2026").And.Contain("$1,620.50");
        expensesHtml.Should().Contain("\"hasPrevious\":true");
        // The embedded JSON escapes & and < so account names can't break out of the script tag
        cashFlowHtml.Should().Contain("Savings \\u0026 investments").And.Contain("\"total\":5000");
        (expensesHtml + cashFlowHtml).Should().NotContain("{{");
    }
}
