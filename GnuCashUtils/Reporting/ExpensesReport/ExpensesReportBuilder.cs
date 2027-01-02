using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GnuCashUtils.Reporting.Shared;

namespace GnuCashUtils.Reporting.ExpensesReport;

/// <summary>What to compare the chosen period with.</summary>
public enum CompareMode
{
    /// <summary>The period right before: March compares with February, a year with the year before.</summary>
    PreviousPeriod,
    /// <summary>The same dates a year earlier. Good for a year to date, or to look past seasons.</summary>
    SamePeriodLastYear,
    None,
}

public static class ComparePeriods
{
    public static (DateOnly From, DateOnly To)? For(DateOnly from, DateOnly to, CompareMode mode) => mode switch
    {
        CompareMode.None => null,
        CompareMode.SamePeriodLastYear => (from.AddMonths(-12), ShiftEnd(to, -12)),
        _ => Previous(from, to),
    };

    /// <summary>
    /// A range that starts on the 1st is counted in calendar months and moves back by that many months, so February
    /// is compared with January (not with the last 28 days of it). Any other range moves back by its length in days.
    /// </summary>
    private static (DateOnly From, DateOnly To) Previous(DateOnly from, DateOnly to)
    {
        if (from.Day == 1)
        {
            var months = (to.Year - from.Year) * 12 + to.Month - from.Month + 1;
            return (from.AddMonths(-months), ShiftEnd(to, -months));
        }

        var days = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        return (previousTo.AddDays(-(days - 1)), previousTo);
    }

    /// <summary>Moves a date by months; the last day of a month stays the last day of its month.</summary>
    private static DateOnly ShiftEnd(DateOnly date, int months)
    {
        var shifted = date.AddMonths(months);
        var wasMonthEnd = date.Day == DateTime.DaysInMonth(date.Year, date.Month);
        return wasMonthEnd
            ? new DateOnly(shifted.Year, shifted.Month, DateTime.DaysInMonth(shifted.Year, shifted.Month))
            : shifted;
    }
}

/// <param name="Account">Full account name, e.g. "Expenses:Food:Groceries".</param>
/// <param name="Amount">Positive is money spent; a refund is negative.</param>
public record ExpenseSplit(DateOnly Date, string Account, decimal Amount);

public enum BucketSize { Day, Month, Year }

/// <param name="Previous">Null when not comparing.</param>
public record ExpenseCategory(string Name, decimal Amount, decimal? Previous);

/// <param name="Label">Of this period's bucket, or of the previous period's when this period has no such bucket.</param>
/// <param name="Previous">Spent in the matching bucket of the previous period. Null when not comparing.</param>
public record ExpenseBucket(string Label, decimal Amount, string? PreviousLabel, decimal? Previous);

public class ExpensesReportData
{
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    public DateOnly? PreviousFrom { get; init; }
    public DateOnly? PreviousTo { get; init; }
    public bool HasPrevious => PreviousFrom != null;
    public required BucketSize BucketSize { get; init; }
    public required decimal Total { get; init; }
    public decimal? PreviousTotal { get; init; }
    /// <summary>Largest spending first.</summary>
    public required IReadOnlyList<ExpenseCategory> Categories { get; init; }
    public required IReadOnlyList<ExpenseBucket> Buckets { get; init; }
}

public static class ExpensesReportBuilder
{
    public static ExpensesReportData Build(
        IReadOnlyCollection<ExpenseSplit> splits, DateOnly from, DateOnly to, CompareMode compare, bool groupByCategory)
    {
        var previous = ComparePeriods.For(from, to, compare);
        var size = SizeFor(from, to);

        var current = splits.Where(s => s.Date >= from && s.Date <= to).ToList();
        var before = previous is { } p
            ? splits.Where(s => s.Date >= p.From && s.Date <= p.To).ToList()
            : [];

        var labels = AccountNames.Labels(current.Concat(before).Select(s => s.Account), groupByCategory);

        var currentByName = current.GroupBy(s => labels[s.Account]).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
        var previousByName = before.GroupBy(s => labels[s.Account]).ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));

        var categories = currentByName.Keys.Union(previousByName.Keys)
            .Select(name => new ExpenseCategory(
                name,
                currentByName.GetValueOrDefault(name),
                previous == null ? null : previousByName.GetValueOrDefault(name)))
            .OrderByDescending(c => c.Amount)
            .ThenByDescending(c => c.Previous ?? 0)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ExpensesReportData
        {
            From = from,
            To = to,
            PreviousFrom = previous?.From,
            PreviousTo = previous?.To,
            BucketSize = size,
            Total = current.Sum(s => s.Amount),
            PreviousTotal = previous == null ? null : before.Sum(s => s.Amount),
            Categories = categories,
            Buckets = Buckets(current, before, from, to, previous, size),
        };
    }

    /// <summary>Days for a month or two, months up to about three years, then years.</summary>
    public static BucketSize SizeFor(DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber + 1;
        if (days <= 62) return BucketSize.Day;
        return days <= 1100 ? BucketSize.Month : BucketSize.Year;
    }

    private static List<ExpenseBucket> Buckets(
        List<ExpenseSplit> current, List<ExpenseSplit> before,
        DateOnly from, DateOnly to, (DateOnly From, DateOnly To)? previous, BucketSize size)
    {
        var currentCount = IndexOf(from, to, size) + 1;
        var count = previous is { } p ? Math.Max(currentCount, IndexOf(p.From, p.To, size) + 1) : currentCount;

        var currentSums = new decimal[count];
        foreach (var s in current) currentSums[IndexOf(from, s.Date, size)] += s.Amount;

        var previousSums = new decimal[count];
        if (previous is { } range)
            foreach (var s in before) previousSums[IndexOf(range.From, s.Date, size)] += s.Amount;

        return Enumerable.Range(0, count)
            .Select(i => new ExpenseBucket(
                Label(i < currentCount ? from : previous!.Value.From, i, size),
                currentSums[i],
                previous == null ? null : Label(previous.Value.From, i, size),
                previous == null ? null : previousSums[i]))
            .ToList();
    }

    /// <summary>Which bucket of a period starting at <paramref name="start"/> a date falls in.</summary>
    private static int IndexOf(DateOnly start, DateOnly date, BucketSize size) => size switch
    {
        BucketSize.Day => date.DayNumber - start.DayNumber,
        BucketSize.Month => (date.Year - start.Year) * 12 + date.Month - start.Month,
        _ => date.Year - start.Year,
    };

    private static string Label(DateOnly start, int index, BucketSize size) => size switch
    {
        BucketSize.Day => start.AddDays(index).ToString("MMM d", CultureInfo.InvariantCulture),
        BucketSize.Month => new DateOnly(start.Year, start.Month, 1).AddMonths(index).ToString("MMM yyyy", CultureInfo.InvariantCulture),
        _ => (start.Year + index).ToString(CultureInfo.InvariantCulture),
    };
}
