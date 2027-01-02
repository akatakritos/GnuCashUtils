using AwesomeAssertions;
using GnuCashUtils.Reporting.ExpensesReport;

namespace GnuCashUtils.Tests.Reporting.ExpensesReport;

public class ComparePeriodsTests
{
    private static (DateOnly From, DateOnly To)? Compare(string from, string to, CompareMode mode) =>
        ComparePeriods.For(DateOnly.Parse(from), DateOnly.Parse(to), mode);

    [Theory]
    [InlineData("2026-03-01", "2026-03-31", "2026-02-01", "2026-02-28")]
    [InlineData("2026-02-01", "2026-02-28", "2026-01-01", "2026-01-31")]
    [InlineData("2026-01-01", "2026-01-31", "2025-12-01", "2025-12-31")]
    [InlineData("2026-01-01", "2026-12-31", "2025-01-01", "2025-12-31")]
    [InlineData("2026-01-01", "2026-03-31", "2025-10-01", "2025-12-31")]
    public void AWholeNumberOfCalendarMonthsIsComparedWithTheMonthsBefore(string from, string to, string expectedFrom, string expectedTo)
    {
        Compare(from, to, CompareMode.PreviousPeriod).Should().Be((DateOnly.Parse(expectedFrom), DateOnly.Parse(expectedTo)));
    }

    [Fact]
    public void AMonthSoFarIsComparedWithTheSameDaysOfTheMonthBefore()
    {
        Compare("2027-01-01", "2027-01-15", CompareMode.PreviousPeriod)
            .Should().Be((new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 15)));
    }

    [Fact]
    public void ARangeNotStartingOnTheFirstIsComparedWithTheSameNumberOfDaysBefore()
    {
        // 10 days: Mar 10 to Mar 19, so the 10 days before are Feb 28 to Mar 9
        Compare("2026-03-10", "2026-03-19", CompareMode.PreviousPeriod)
            .Should().Be((new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 9)));
    }

    [Fact]
    public void SamePeriodLastYearMovesBothDatesBackAYear()
    {
        Compare("2026-01-01", "2026-06-15", CompareMode.SamePeriodLastYear)
            .Should().Be((new DateOnly(2025, 1, 1), new DateOnly(2025, 6, 15)));
    }

    [Fact]
    public void SamePeriodLastYearKeepsTheLastDayOfAMonthTheLastDay()
    {
        // 2024 is a leap year; February 2023 has no 29th
        Compare("2024-02-01", "2024-02-29", CompareMode.SamePeriodLastYear)
            .Should().Be((new DateOnly(2023, 2, 1), new DateOnly(2023, 2, 28)));
    }

    [Fact]
    public void NoneMeansNoComparison()
    {
        Compare("2026-03-01", "2026-03-31", CompareMode.None).Should().BeNull();
    }
}

public class ExpensesReportBuilderTests
{
    private static ExpenseSplit S(string date, string account, decimal amount) => new(DateOnly.Parse(date), account, amount);

    private static readonly List<ExpenseSplit> Splits =
    [
        S("2026-03-05", "Expenses:Food:Groceries", 100),
        S("2026-03-20", "Expenses:Food:Restaurants", 50),
        S("2026-03-10", "Expenses:Housing:Rent", 1000),
        S("2026-02-04", "Expenses:Food:Groceries", 80),
        S("2026-02-14", "Expenses:Housing:Rent", 1000),
        S("2025-06-01", "Expenses:Food:Groceries", 9999), // in neither period
    ];

    private static ExpensesReportData March(CompareMode compare = CompareMode.PreviousPeriod, bool group = true, List<ExpenseSplit>? splits = null) =>
        ExpensesReportBuilder.Build(splits ?? Splits, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), compare, group);

    [Fact]
    public void TotalsThePeriodAndThePeriodBefore()
    {
        var data = March();

        data.Total.Should().Be(1150);
        data.PreviousTotal.Should().Be(1080);
        data.PreviousFrom.Should().Be(new DateOnly(2026, 2, 1));
        data.PreviousTo.Should().Be(new DateOnly(2026, 2, 28));
    }

    [Fact]
    public void CategoriesAreLargestFirstWithTheirPreviousAmounts()
    {
        var data = March();

        data.Categories.Should().Equal(
            new ExpenseCategory("Housing", 1000, 1000),
            new ExpenseCategory("Food", 150, 80));
    }

    [Fact]
    public void WithoutGroupingEachAccountIsItsOwnRow()
    {
        var data = March(group: false);

        data.Categories.Select(c => c.Name).Should().Equal("Housing:Rent", "Food:Groceries", "Food:Restaurants");
    }

    [Fact]
    public void ACategoryOnlySpentOnInThePreviousPeriodIsStillListed()
    {
        var splits = Splits.Append(S("2026-02-20", "Expenses:Travel:Air", 200)).ToList();

        var data = March(splits: splits);

        data.Categories.Should().Contain(new ExpenseCategory("Travel", 0, 200));
    }

    [Fact]
    public void WithoutComparingThereAreNoPreviousNumbers()
    {
        var data = March(CompareMode.None);

        data.HasPrevious.Should().BeFalse();
        data.PreviousTotal.Should().BeNull();
        data.Categories.Should().OnlyContain(c => c.Previous == null);
        data.Buckets.Should().OnlyContain(b => b.Previous == null);
    }

    [Fact]
    public void RefundsTakeAwayFromTheTotal()
    {
        var splits = Splits.Append(S("2026-03-12", "Expenses:Food:Groceries", -30)).ToList();

        March(splits: splits).Total.Should().Be(1120);
    }

    [Fact]
    public void AMonthIsShownDayByDayAlongsideTheMonthBefore()
    {
        var data = March();

        data.BucketSize.Should().Be(BucketSize.Day);
        data.Buckets.Should().HaveCount(31);
        data.Buckets[0].Label.Should().Be("Mar 1");
        data.Buckets[4].Should().Be(new ExpenseBucket("Mar 5", 100, "Feb 5", 0));
        data.Buckets[3].Previous.Should().Be(80, "Feb 4 lines up with Mar 4");
        data.Buckets[9].Amount.Should().Be(1000);
    }

    [Fact]
    public void AShorterMonthBeforeStillFitsAndALongerOneGetsExtraBuckets()
    {
        // February (28 days) against the January before it (31 days)
        var splits = new List<ExpenseSplit> { S("2026-01-30", "Expenses:Food", 40), S("2026-02-02", "Expenses:Food", 10) };

        var data = ExpensesReportBuilder.Build(splits, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), CompareMode.PreviousPeriod, true);

        data.Buckets.Should().HaveCount(31);
        data.Buckets[29].Should().Be(new ExpenseBucket("Jan 30", 0, "Jan 30", 40));
    }

    [Fact]
    public void AYearIsShownMonthByMonth()
    {
        var splits = new List<ExpenseSplit> { S("2026-01-15", "Expenses:Food", 10), S("2026-12-01", "Expenses:Food", 20), S("2025-12-31", "Expenses:Food", 5) };

        var data = ExpensesReportBuilder.Build(splits, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), CompareMode.PreviousPeriod, true);

        data.BucketSize.Should().Be(BucketSize.Month);
        data.Buckets.Should().HaveCount(12);
        data.Buckets[0].Should().Be(new ExpenseBucket("Jan 2026", 10, "Jan 2025", 0));
        data.Buckets[11].Should().Be(new ExpenseBucket("Dec 2026", 20, "Dec 2025", 5));
    }

    [Theory]
    [InlineData("2026-03-01", "2026-04-30", BucketSize.Day)]
    [InlineData("2026-03-01", "2026-05-02", BucketSize.Month)]
    [InlineData("2023-01-01", "2025-12-31", BucketSize.Month)]
    [InlineData("2020-01-01", "2025-12-31", BucketSize.Year)]
    public void BucketSizeFollowsTheLengthOfThePeriod(string from, string to, BucketSize expected)
    {
        ExpensesReportBuilder.SizeFor(DateOnly.Parse(from), DateOnly.Parse(to)).Should().Be(expected);
    }

    [Fact]
    public void NothingSpentGivesAnEmptyReport()
    {
        var data = March(splits: []);

        data.Total.Should().Be(0);
        data.Categories.Should().BeEmpty();
        data.Buckets.Should().HaveCount(31);
    }
}
