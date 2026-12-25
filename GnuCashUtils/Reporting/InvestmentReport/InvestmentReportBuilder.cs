using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Reporting.InvestmentReport;

/// <summary>Pure assembly of the report from fund splits, accounts and prices. No IO, so it's directly testable.</summary>
public static class InvestmentReportBuilder
{
    /// <summary>A price older than this at the start or end of the period gets a note, since the valuation may be off.</summary>
    private const int StalePriceDays = 45;

    /// <param name="from">First day of the period, or null for everything since tracking began.</param>
    /// <param name="to">Last day of the period. Holdings are shown as of this date.</param>
    public static InvestmentReportData Build(
        IReadOnlyCollection<FundSplit> splits,
        IReadOnlyCollection<FundAccount> accounts,
        PriceBook prices,
        DateOnly? from,
        DateOnly to)
    {
        var byGuid = accounts.ToDictionary(a => a.Guid);
        var notes = new List<string>();
        var staleNotes = new HashSet<string>();

        var endResult = BasisCalculator.Calculate(splits.Where(s => s.Date <= to).ToList());
        var startResult = from == null ? null : BasisCalculator.Calculate(splits.Where(s => s.Date < from).ToList());

        // Value of the open lots at a date. A fund with no price yet is valued at cost
        decimal ValueOf(OpenLot lot, DateOnly date)
        {
            if (!byGuid.TryGetValue(lot.AccountGuid, out var account)) return lot.Basis;
            var price = prices.At(account.Symbol, date);
            if (price == null) return lot.Basis;
            if (date.DayNumber - price.Date.DayNumber > StalePriceDays)
                staleNotes.Add($"{account.Symbol} on {date:MMM d, yyyy} (latest price was {price.Date:MMM d, yyyy})");
            return lot.Shares * price.Price;
        }

        var owners = BuildOwners(endResult, byGuid, prices, to, notes);
        var earnings = BuildEarnings(endResult, startResult, byGuid, splits, from, to, ValueOf);

        var lastEntry = splits.Where(s => s.Date <= to).Select(s => (DateOnly?)s.Date).DefaultIfEmpty(null).Max();
        var latestPrice = endResult.OpenLots.Select(l => l.AccountGuid).Distinct()
            .Where(g => byGuid.ContainsKey(g))
            .Select(g => prices.At(byGuid[g].Symbol, to)?.Date).DefaultIfEmpty(null).Max();

        if (staleNotes.Count > 0)
            notes.Add("Prices were a while out of date for: " + string.Join("; ", staleNotes.OrderBy(x => x)) +
                      ". Those valuations may be off.");

        return new InvestmentReportData
        {
            AsOf = to,
            From = from,
            Owners = owners,
            Notes = notes,
            Warnings = endResult.Warnings,
            Earnings = earnings,
            LastEntry = lastEntry,
            LatestPrice = latestPrice,
        };
    }

    private static List<OwnerGroup> BuildOwners(BasisResult result, Dictionary<string, FundAccount> byGuid, PriceBook prices,
        DateOnly to, List<string> notes)
    {
        var owners = new List<OwnerGroup>();
        foreach (var ownerGroup in result.OpenLots
                     .Where(l => byGuid.ContainsKey(l.AccountGuid))
                     .GroupBy(l => byGuid[l.AccountGuid].ParentFullName)
                     .OrderBy(g => g.Key))
        {
            var funds = new List<FundRow>();
            foreach (var fundLots in ownerGroup.GroupBy(l => l.AccountGuid)
                         .OrderBy(g => byGuid[g.Key].Name))
            {
                var account = byGuid[fundLots.Key];
                var price = prices.At(account.Symbol, to);

                var lots = fundLots.OrderBy(l => l.Acquired).Select(l => new LotRow
                {
                    Acquired = l.Acquired,
                    Shares = l.Shares,
                    Paid = l.Basis,
                    MarketValue = price == null ? l.Basis : l.Shares * price.Price,
                    Origin = l.Origin,
                    BasisEstimated = l.BasisEstimated,
                }).ToList();

                funds.Add(new FundRow
                {
                    Name = account.Name,
                    Symbol = account.Symbol,
                    Shares = lots.Sum(l => l.Shares),
                    Paid = lots.Sum(l => l.Paid),
                    Price = price,
                    Lots = lots,
                });
            }

            var first = byGuid[ownerGroup.First().AccountGuid];
            owners.Add(new OwnerGroup
            {
                Name = first.ParentName,
                FullName = first.ParentFullName,
                Funds = funds,
            });
        }

        foreach (var f in owners.SelectMany(o => o.Funds).Where(f => f.MissingPrice))
            notes.Add($"No price found for {f.Symbol}; {f.Name} is valued at cost.");

        return owners;
    }

    private static EarningsSummary BuildEarnings(BasisResult end, BasisResult? start, Dictionary<string, FundAccount> byGuid,
        IReadOnlyCollection<FundSplit> splits, DateOnly? from, DateOnly to, Func<OpenLot, DateOnly, decimal> valueOf)
    {
        string OwnerOf(string accountGuid) => byGuid.TryGetValue(accountGuid, out var a) ? a.ParentFullName : "(unknown)";

        var flows = end.Flows.Where(f => from == null || f.Date >= from).ToList();
        var dayBeforeFrom = from?.AddDays(-1);

        var endValues = end.OpenLots.Select(l => (Owner: OwnerOf(l.AccountGuid), Value: valueOf(l, to))).ToList();
        var startValues = start == null
            ? []
            : start.OpenLots.Select(l => (Owner: OwnerOf(l.AccountGuid), Value: valueOf(l, dayBeforeFrom!.Value))).ToList();

        EarningsRow Row(string name, Func<string, bool> inOwner) => new()
        {
            Name = name,
            Start = startValues.Where(v => inOwner(v.Owner)).Sum(v => v.Value),
            Value = endValues.Where(v => inOwner(v.Owner)).Sum(v => v.Value),
            MoneyIn = flows.Where(f => f.Kind == FlowKind.MoneyIn && inOwner(OwnerOf(f.AccountGuid))).Sum(f => f.Amount),
            MoneyOut = flows.Where(f => f.Kind == FlowKind.MoneyOut && inOwner(OwnerOf(f.AccountGuid))).Sum(f => f.Amount),
            Payouts = flows.Where(f => f.Kind == FlowKind.Payout && inOwner(OwnerOf(f.AccountGuid))).Sum(f => f.Amount),
        };

        // Only list accounts that held something or had activity in the period
        var ownerNames = endValues.Select(v => v.Owner)
            .Concat(startValues.Select(v => v.Owner))
            .Concat(flows.Select(f => OwnerOf(f.AccountGuid)))
            .Distinct().OrderBy(n => n).ToList();

        var rows = ownerNames
            .Select(o => Row(byGuid.Values.FirstOrDefault(a => a.ParentFullName == o)?.ParentName ?? o, x => x == o))
            .ToList();

        var years = flows.Where(f => f.Kind == FlowKind.Payout).GroupBy(f => f.Date.Year).OrderBy(g => g.Key)
            .Select(g => new PayoutYear { Year = g.Key, Amount = g.Sum(f => f.Amount) }).ToList();

        var tracking = splits.Where(s => s.Origin == LotOrigin.OpeningBalance).Select(s => (DateOnly?)s.Date).DefaultIfEmpty(null).Min();

        return new EarningsSummary
        {
            Total = Row("All investments", _ => true),
            Owners = rows,
            PayoutsByYear = years,
            From = from,
            To = to,
            TrackingStarted = tracking,
        };
    }
}
