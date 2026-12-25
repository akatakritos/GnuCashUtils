using System;
using System.Collections.Generic;
using System.Linq;
using GnuCashUtils.Reporting.InvestmentReport;

namespace GnuCashUtils.Reporting.ValueOverTime;

public record ValuePoint(DateOnly Date, IReadOnlyDictionary<string, decimal> ByOwner, decimal NetPutIn)
{
    public decimal Total => ByOwner.Values.Sum();
}

public class ValueOverTimeData
{
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    /// <summary>Top-level account names (e.g. "Matt IRA"), largest current value first, so the biggest band sits at the bottom.</summary>
    public required IReadOnlyList<string> Owners { get; init; }
    public required IReadOnlyList<ValuePoint> Points { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
}

/// <summary>
/// Value of the funds on a series of dates: shares held on each date times the latest price on or before it,
/// grouped by the account that holds the funds.
/// </summary>
public static class ValueOverTimeBuilder
{
    public static ValueOverTimeData Build(
        IReadOnlyCollection<FundSplit> splits,
        IReadOnlyCollection<FundAccount> accounts,
        PriceBook prices,
        DateOnly? from,
        DateOnly to)
    {
        var byGuid = accounts.ToDictionary(a => a.Guid);
        var relevant = splits.Where(s => s.Date <= to && byGuid.ContainsKey(s.AccountGuid)).OrderBy(s => s.Date).ToList();
        var start = from ?? (relevant.Count > 0 ? relevant[0].Date : to);
        if (start > to) start = to;

        var flows = BasisCalculator.Calculate(splits.Where(s => s.Date <= to).ToList()).Flows
            .Where(f => f.Kind is FlowKind.MoneyIn or FlowKind.MoneyOut)
            .OrderBy(f => f.Date).ToList();

        var splitsByAccount = relevant.GroupBy(s => s.AccountGuid).ToDictionary(g => g.Key, g => g.ToList());
        var notes = new List<string>();
        var unpriced = new HashSet<string>();

        decimal ValueOn(string accountGuid, DateOnly date)
        {
            var account = byGuid[accountGuid];
            var held = splitsByAccount[accountGuid].Where(s => s.Date <= date).ToList();
            var shares = held.Sum(s => s.Shares);
            if (shares <= 0.0005m) return 0;

            var price = prices.At(account.Symbol, date);
            if (price != null) return shares * price.Price;

            // No price yet: fall back to what the latest purchase cost per share
            unpriced.Add(account.Symbol);
            var last = held.Last(s => s.Shares > 0);
            return shares * (last.Value / last.Shares);
        }

        var points = new List<ValuePoint>();
        foreach (var date in SampleDates(start, to))
        {
            var byOwner = new Dictionary<string, decimal>();
            foreach (var accountGuid in splitsByAccount.Keys)
            {
                var v = ValueOn(accountGuid, date);
                if (v == 0) continue;
                var owner = byGuid[accountGuid].ParentName;
                byOwner[owner] = byOwner.GetValueOrDefault(owner) + v;
            }

            var net = flows.Where(f => f.Date <= date).Sum(f => f.Kind == FlowKind.MoneyIn ? f.Amount : -f.Amount);
            points.Add(new ValuePoint(date, byOwner, net));
        }

        var last = points[^1].ByOwner;
        var owners = points.SelectMany(p => p.ByOwner.Keys).Distinct()
            .OrderByDescending(o => last.GetValueOrDefault(o))
            .ThenBy(o => o).ToList();

        if (unpriced.Count > 0)
            notes.Add("No price yet for " + string.Join(", ", unpriced.OrderBy(x => x)) +
                      " on some early dates, so those are valued at what the latest purchase cost.");

        return new ValueOverTimeData { From = start, To = to, Owners = owners, Points = points, Notes = notes };
    }

    /// <summary>The start date, then month-ends (quarter-ends for ranges over five years), then the end date.</summary>
    public static IReadOnlyList<DateOnly> SampleDates(DateOnly from, DateOnly to)
    {
        var step = (to.Year - from.Year) * 12 + to.Month - from.Month > 60 ? 3 : 1;
        var dates = new List<DateOnly> { from };

        var month = new DateOnly(from.Year, from.Month, 1);
        while (true)
        {
            var monthEnd = month.AddMonths(1).AddDays(-1);
            if (monthEnd >= to) break;
            if (monthEnd > from && (step == 1 || monthEnd.Month % 3 == 0))
                dates.Add(monthEnd);
            month = month.AddMonths(1);
        }

        if (dates[^1] != to) dates.Add(to);
        return dates.Distinct().OrderBy(d => d).ToList();
    }
}
