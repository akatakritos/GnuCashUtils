using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Reporting.InvestmentReport;

/// <summary>Where a lot of shares came from. Shown in the report so odd basis numbers are explainable.</summary>
public enum LotOrigin
{
    /// <summary>Bought or transferred in from a non-income account.</summary>
    Purchase,

    /// <summary>Bought with a dividend / capital gain distribution (counter split is an income account).</summary>
    Reinvest,

    /// <summary>From an Opening Balances (equity) split. The recorded value may not be the real cost.</summary>
    OpeningBalance,

    /// <summary>Moved here from another fund account (e.g. share class conversion). Basis and dates carried over.</summary>
    Conversion,
}

/// <summary>One mutual fund split, already joined to its transaction. Shares &gt; 0 is an acquisition, &lt; 0 a disposal.</summary>
public record FundSplit(
    string TxGuid,
    DateOnly Date,
    string Description,
    string AccountGuid,
    decimal Shares,
    decimal Value,
    LotOrigin Origin);

public class OpenLot
{
    public required string AccountGuid { get; init; }
    public required DateOnly Acquired { get; init; }
    public required decimal Shares { get; set; }
    public required decimal Basis { get; set; }
    public required LotOrigin Origin { get; init; }
    /// <summary>The origin before any conversion, so a converted opening balance still shows as estimated.</summary>
    public required bool BasisEstimated { get; init; }
    /// <summary>True if these shares were bought with a payout (dividend or capital gain), so their cost is earnings, not money you put in. Survives conversions.</summary>
    public bool IsReinvested { get; init; }
    public decimal CostPerShare => Shares == 0 ? 0 : Basis / Shares;
}

/// <summary>A (portion of a) lot that was sold. Gain is proceeds minus basis.</summary>
public record RealizedSale(
    string AccountGuid,
    string TxGuid,
    DateOnly SoldOn,
    string Description,
    DateOnly Acquired,
    decimal Shares,
    decimal Proceeds,
    decimal Basis,
    bool BasisEstimated,
    bool Reinvested = false)
{
    public decimal Gain => Proceeds - Basis;
}

public enum FlowKind
{
    /// <summary>Money you put in (or an opening balance). Not a payout and not a move between funds.</summary>
    MoneyIn,

    /// <summary>A dividend or capital gain that was reinvested.</summary>
    Payout,

    /// <summary>Proceeds from a sale that left the fund (not a conversion into another fund).</summary>
    MoneyOut,
}

/// <summary>A dated movement of money in or out of the funds. Share class conversions produce none.</summary>
public record FlowEvent(DateOnly Date, string AccountGuid, FlowKind Kind, decimal Amount);

public record DataWarning(string TxGuid, DateOnly Date, string Description, string Message);

public class BasisResult
{
    public required IReadOnlyList<OpenLot> OpenLots { get; init; }
    public required IReadOnlyList<RealizedSale> Sales { get; init; }
    public required IReadOnlyList<DataWarning> Warnings { get; init; }
    public required IReadOnlyList<FlowEvent> Flows { get; init; }
}

/// <summary>
/// Turns a chronological list of fund splits into open lots (remaining shares with cost basis) and realized sales,
/// using FIFO matching. A transaction that disposes of shares in one fund account and acquires shares in another for
/// the same dollar value (a share class conversion) is treated as a transfer: no gain, basis and acquisition date carry over.
/// </summary>
public static class BasisCalculator
{
    private const decimal ShareTolerance = 0.0005m;
    private const decimal ValueTolerance = 0.01m;

    public static BasisResult Calculate(IEnumerable<FundSplit> splits)
    {
        var lots = new Dictionary<string, List<OpenLot>>();
        var sales = new List<RealizedSale>();
        var warnings = new List<DataWarning>();
        var flows = new List<FlowEvent>();

        List<OpenLot> LotsFor(string account) =>
            lots.TryGetValue(account, out var l) ? l : lots[account] = [];

        // Stable order: date, then transaction, so every transaction's splits are handled together
        var transactions = splits
            .GroupBy(s => s.TxGuid)
            .OrderBy(g => g.Min(s => s.Date))
            .ThenBy(g => g.Key, StringComparer.Ordinal);

        foreach (var tx in transactions)
        {
            var disposals = tx.Where(s => s.Shares < 0).ToList();
            var acquisitions = tx.Where(s => s.Shares > 0).ToList();
            var date = tx.Min(s => s.Date);
            var description = tx.First().Description;

            var soldValue = disposals.Sum(s => -s.Value);
            var boughtValue = acquisitions.Sum(s => s.Value);
            var isTransfer = disposals.Count > 0 && acquisitions.Count > 0
                             && Math.Abs(soldValue - boughtValue) <= ValueTolerance
                             && disposals.Select(d => d.AccountGuid).Intersect(acquisitions.Select(a => a.AccountGuid)).Count() == 0;

            var consumed = new List<Consumed>();

            foreach (var d in disposals)
            {
                var consumedHere = Consume(LotsFor(d.AccountGuid), -d.Shares, out var shortfall);
                if (shortfall > ShareTolerance)
                    warnings.Add(new DataWarning(tx.Key, date, description,
                        $"Sold {-d.Shares:0.###} shares but only {-d.Shares - shortfall:0.###} were held. Missing {shortfall:0.###} shares have no basis."));

                // Allocate this split's proceeds across the lots it consumed, proportional to shares
                var proceeds = -d.Value;
                foreach (var c in consumedHere)
                {
                    c.Proceeds = proceeds * c.Shares / -d.Shares;
                    c.AccountGuid = d.AccountGuid;
                }

                // Shares with no matching lot: the whole shortfall is proceeds with zero basis
                if (shortfall > ShareTolerance)
                {
                    consumedHere.Add(new Consumed(d.Date, shortfall, 0, false)
                        { Proceeds = proceeds * shortfall / -d.Shares, AccountGuid = d.AccountGuid });
                }

                consumed.AddRange(consumedHere);

                if (!isTransfer)
                {
                    foreach (var c in consumedHere)
                        sales.Add(new RealizedSale(d.AccountGuid, tx.Key, d.Date, d.Description,
                            c.Acquired, c.Shares, c.Proceeds, c.Basis, c.BasisEstimated, c.Reinvested));
                }
            }

            if (!isTransfer)
            {
                foreach (var a in acquisitions)
                    flows.Add(new FlowEvent(a.Date, a.AccountGuid, a.Origin == LotOrigin.Reinvest ? FlowKind.Payout : FlowKind.MoneyIn, a.Value));
                foreach (var d in disposals)
                    flows.Add(new FlowEvent(d.Date, d.AccountGuid, FlowKind.MoneyOut, -d.Value));
            }

            if (isTransfer)
            {
                var totalShares = consumed.Sum(c => c.Shares);
                foreach (var a in acquisitions)
                {
                    var fraction = boughtValue == 0 ? 0 : a.Value / boughtValue;
                    foreach (var c in consumed)
                    {
                        // The incoming shares keep this lot's acquisition date and its slice of basis
                        var lotFraction = totalShares == 0 ? 0 : c.Shares / totalShares;
                        LotsFor(a.AccountGuid).Add(new OpenLot
                        {
                            AccountGuid = a.AccountGuid,
                            Acquired = c.Acquired,
                            Shares = a.Shares * fraction * lotFraction,
                            Basis = c.Basis * fraction,
                            Origin = LotOrigin.Conversion,
                            BasisEstimated = c.BasisEstimated,
                            IsReinvested = c.Reinvested,
                        });
                    }
                }
            }
            else
            {
                foreach (var a in acquisitions)
                    LotsFor(a.AccountGuid).Add(new OpenLot
                    {
                        AccountGuid = a.AccountGuid,
                        Acquired = a.Date,
                        Shares = a.Shares,
                        Basis = a.Value,
                        Origin = a.Origin,
                        BasisEstimated = a.Origin == LotOrigin.OpeningBalance,
                        IsReinvested = a.Origin == LotOrigin.Reinvest,
                    });
            }
        }

        return new BasisResult
        {
            OpenLots = lots.Values.SelectMany(l => l).Where(l => l.Shares > ShareTolerance).ToList(),
            Sales = sales,
            Warnings = warnings,
            Flows = flows,
        };
    }

    private sealed class Consumed(DateOnly acquired, decimal shares, decimal basis, bool estimated, bool reinvested = false)
    {
        public DateOnly Acquired { get; } = acquired;
        public decimal Shares { get; } = shares;
        public decimal Basis { get; } = basis;
        public bool BasisEstimated { get; } = estimated;
        public bool Reinvested { get; } = reinvested;
        public decimal Proceeds { get; set; }
        public string AccountGuid { get; set; } = "";
    }

    /// <summary>Removes <paramref name="shares"/> from the oldest lots first, splitting the last lot if needed.</summary>
    private static List<Consumed> Consume(List<OpenLot> lots, decimal shares, out decimal shortfall)
    {
        var result = new List<Consumed>();
        var remaining = shares;

        foreach (var lot in lots.OrderBy(l => l.Acquired).ToList())
        {
            if (remaining <= ShareTolerance) break;
            if (lot.Shares <= 0) continue;

            var take = Math.Min(lot.Shares, remaining);
            var basis = take == lot.Shares ? lot.Basis : lot.Basis * take / lot.Shares;
            result.Add(new Consumed(lot.Acquired, take, basis, lot.BasisEstimated, lot.IsReinvested));

            lot.Shares -= take;
            lot.Basis -= basis;
            remaining -= take;

            if (lot.Shares <= ShareTolerance)
                lots.Remove(lot);
        }

        shortfall = remaining > ShareTolerance ? remaining : 0;
        return result;
    }
}
