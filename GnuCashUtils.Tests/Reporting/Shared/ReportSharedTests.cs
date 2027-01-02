using System.Reactive.Concurrency;
using AwesomeAssertions;
using GnuCashUtils.Reporting.Shared;
using ReactiveUI;

namespace GnuCashUtils.Tests.Reporting.Shared;

/// <summary>A clock stuck on one day.</summary>
public class TestClock(DateTime local) : TimeProvider
{
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    public override DateTimeOffset GetUtcNow() => new(local, TimeSpan.Zero);
}

public class ReportDateRangeTests
{
    private static readonly DateTime Today = new(2026, 12, 24);

    private static ReportDateRange Build()
    {
        RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
        return new ReportDateRange(new TestClock(Today));
    }

    [Fact]
    public void StartsOnLastMonth()
    {
        var range = Build();

        range.From.Should().Be(new DateTime(2026, 11, 1));
        range.To.Should().Be(new DateTime(2026, 11, 30));
    }

    [Fact]
    public void LastMonthAcrossNewYearIsDecember()
    {
        RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
        var range = new ReportDateRange(new TestClock(new DateTime(2027, 1, 1)));

        range.From.Should().Be(new DateTime(2026, 12, 1));
        range.To.Should().Be(new DateTime(2026, 12, 31));
    }

    [Fact]
    public void ThisMonthRunsFromTheFirstToToday()
    {
        var range = Build();

        range.ThisMonthCommand.Execute().Subscribe(_ => { });

        range.From.Should().Be(new DateTime(2026, 12, 1));
        range.To.Should().Be(Today);
    }

    [Fact]
    public void ThisYearRunsFromJanuaryFirstToToday()
    {
        var range = Build();

        range.ThisYearCommand.Execute().Subscribe(_ => { });

        range.From.Should().Be(new DateTime(2026, 1, 1));
        range.To.Should().Be(Today);
    }

    [Fact]
    public void LastYearCoversTheWholeOfLastYear()
    {
        var range = Build();

        range.LastYearCommand.Execute().Subscribe(_ => { });

        range.From.Should().Be(new DateTime(2025, 1, 1));
        range.To.Should().Be(new DateTime(2025, 12, 31));
    }

    [Fact]
    public void Last12MonthsIsExactlyTwelveMonthsEndingToday()
    {
        var range = Build();

        range.Last12MonthsCommand.Execute().Subscribe(_ => { });

        range.From.Should().Be(new DateTime(2025, 12, 25));
        range.To.Should().Be(Today);
    }

    [Theory]
    [InlineData(2026, 6, 1, 2026, 1, 1, false)]
    [InlineData(2026, 1, 1, 2026, 1, 1, true)]
    [InlineData(2026, 1, 1, 2026, 6, 1, true)]
    public void IsValidOnlyWhenTheStartIsNotAfterTheEnd(int fy, int fm, int fd, int ty, int tm, int td, bool expected)
    {
        var range = Build();
        var valid = false;
        range.IsValid.Subscribe(v => valid = v);

        range.From = new DateTime(fy, fm, fd);
        range.To = new DateTime(ty, tm, td);

        valid.Should().Be(expected);
    }

    [Fact]
    public void IsNotValidWhenADateIsCleared()
    {
        var range = Build();
        var valid = true;
        range.IsValid.Subscribe(v => valid = v);

        range.From = null;

        valid.Should().BeFalse();
    }
}

public class AccountSelectionTests
{
    private static readonly ReportAccount Groceries = new("g", "Groceries", "Expenses:Food:Groceries", "EXPENSE");
    private static readonly ReportAccount Restaurants = new("r", "Restaurants", "Expenses:Food:Restaurants", "EXPENSE");
    private static readonly ReportAccount Rent = new("rent", "Rent", "Expenses:Housing:Rent", "EXPENSE");

    private static AccountSelection Build()
    {
        RxSchedulers.MainThreadScheduler = ImmediateScheduler.Instance;
        var selection = new AccountSelection();
        selection.Load([Groceries, Restaurants, Rent]);
        return selection;
    }

    [Fact]
    public void EverythingStartsSelected()
    {
        var selection = Build();

        selection.SelectedAccounts.Should().BeEquivalentTo([Groceries, Restaurants, Rent]);
        selection.SelectedCount.Should().Be(3);
        selection.Summary.Should().Be("3 of 3 selected");
    }

    [Fact]
    public void UntickingAnAccountLeavesItOutAndUpdatesTheCount()
    {
        var selection = Build();

        selection.Items[1].IsSelected = false;

        selection.SelectedAccounts.Should().BeEquivalentTo([Groceries, Rent]);
        selection.Summary.Should().Be("2 of 3 selected");
    }

    [Fact]
    public void NoneUnticksEverything()
    {
        var selection = Build();

        selection.SelectNoneCommand.Execute().Subscribe(_ => { });

        selection.SelectedCount.Should().Be(0);
        selection.Summary.Should().Be("0 of 3 selected");
    }

    [Fact]
    public void AllTicksEverythingAgain()
    {
        var selection = Build();
        selection.SelectNoneCommand.Execute().Subscribe(_ => { });

        selection.SelectAllCommand.Execute().Subscribe(_ => { });

        selection.SelectedCount.Should().Be(3);
    }

    [Fact]
    public void TheFilterNarrowsTheListIgnoringCase()
    {
        var selection = Build();

        selection.Filter = "food";

        selection.Visible.Select(v => v.FullName).Should().Equal("Expenses:Food:Groceries", "Expenses:Food:Restaurants");
    }

    [Fact]
    public void AllAndNoneOnlyTouchWhatTheFilterShows()
    {
        var selection = Build();
        selection.Filter = "food";

        selection.SelectNoneCommand.Execute().Subscribe(_ => { });

        selection.SelectedAccounts.Should().BeEquivalentTo([Rent]);

        selection.Filter = "";
        selection.Visible.Should().HaveCount(3, "clearing the filter shows everything again");
    }

    [Fact]
    public void ReloadingKeepsWhatWasUntickedAndTicksNewAccounts()
    {
        var selection = Build();
        selection.Items.Single(i => i.Account == Rent).IsSelected = false;
        var newcomer = new ReportAccount("t", "Travel", "Expenses:Travel", "EXPENSE");

        selection.Load([Groceries, Rent, newcomer]);

        selection.SelectedAccounts.Should().BeEquivalentTo([Groceries, newcomer]);
    }
}

public class AccountNamesTests
{
    [Fact]
    public void DropsTheTopLevelAccountAllNamesShare()
    {
        var labels = AccountNames.Labels(["Expenses:Food:Groceries", "Expenses:Housing:Rent"], byCategory: false);

        labels["Expenses:Food:Groceries"].Should().Be("Food:Groceries");
        labels["Expenses:Housing:Rent"].Should().Be("Housing:Rent");
    }

    [Fact]
    public void ByCategoryFoldsSubAccountsIntoTheirCategory()
    {
        var labels = AccountNames.Labels(["Expenses:Food:Groceries", "Expenses:Food:Restaurants", "Expenses:Housing:Rent"], byCategory: true);

        labels["Expenses:Food:Groceries"].Should().Be("Food");
        labels["Expenses:Food:Restaurants"].Should().Be("Food");
        labels["Expenses:Housing:Rent"].Should().Be("Housing");
    }

    [Fact]
    public void KeepsTheTopLevelWhenTheNamesDoNotShareOne()
    {
        var labels = AccountNames.Labels(["Expenses:Food", "Taxes:Federal"], byCategory: true);

        labels["Expenses:Food"].Should().Be("Expenses:Food");
        labels["Taxes:Federal"].Should().Be("Taxes:Federal");
    }

    [Fact]
    public void AnAccountDirectlyUnderTheRootKeepsItsName()
    {
        var labels = AccountNames.Labels(["Groceries", "Expenses:Food"], byCategory: true);

        labels["Groceries"].Should().Be("Groceries");
    }

    [Fact]
    public void NothingGivesNothing()
    {
        AccountNames.Labels([], byCategory: true).Should().BeEmpty();
    }
}

public class ReportFormatTests
{
    [Fact]
    public void AWholeYearIsJustTheYear() =>
        ReportFormat.Period(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)).Should().Be("2026");

    [Fact]
    public void AWholeMonthIsTheMonthAndYear() =>
        ReportFormat.Period(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)).Should().Be("February 2026");

    [Fact]
    public void AnythingElseIsSpelledOut() =>
        ReportFormat.Period(new DateOnly(2026, 3, 5), new DateOnly(2026, 4, 2)).Should().Be("Mar 5, 2026 \u2013 Apr 2, 2026");

    [Fact]
    public void MoneyIsFormattedAsDollars()
    {
        ReportFormat.Money(1234.5m).Should().Be("$1,234.50");
        ReportFormat.Money(-20m, 0).Should().Be("-$20");
    }
}
