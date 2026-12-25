using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace GnuCashUtils.Reporting.InvestmentReport;

/// <summary>A fund account as it appears in the GnuCash tree.</summary>
public record FundAccount(string Guid, string Name, string FullName, string ParentFullName, string ParentName, string Symbol);

public record LatestPrice(decimal Price, DateOnly Date);

public class InvestmentReportData
{
    public required DateOnly AsOf { get; init; }
    public DateOnly? From { get; init; }
    public required EarningsSummary Earnings { get; init; }
    public required IReadOnlyList<OwnerGroup> Owners { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public required IReadOnlyList<DataWarning> Warnings { get; init; }

    /// <summary>Date of the newest transaction in the period, so you can see how current the data is.</summary>
    public DateOnly? LastEntry { get; init; }
    public DateOnly? LatestPrice { get; init; }
    public string FreshnessLabel => LastEntry == null ? "" :
        $"Latest entry {LastEntry.Value:MMM d, yyyy}" + (LatestPrice == null ? "" : $", latest price {LatestPrice.Value:MMM d, yyyy}") + ".";

    public bool HasWarnings => Warnings.Count > 0;
    public bool HasNotes => Notes.Count > 0;
    public string FormattedAsOf => AsOf.ToString("yyyy-MM-dd");
}

/// <summary>
/// "How much have I earned?" Earned = worth at the end - worth at the start - money put in during the period (net of money taken out).
/// Payouts (dividends and capital gains) that were reinvested count as earnings, not as money put in.
/// </summary>
public class EarningsRow
{
    public required string Name { get; init; }
    /// <summary>Worth at the start of the period. Zero for "all time".</summary>
    public decimal Start { get; init; }
    /// <summary>Opening balances and money you put in during the period, excluding reinvested payouts.</summary>
    public required decimal MoneyIn { get; init; }
    /// <summary>Sale proceeds during the period. Includes money moved between funds, which cancels against MoneyIn.</summary>
    public required decimal MoneyOut { get; init; }
    /// <summary>Worth at the end of the period.</summary>
    public required decimal Value { get; init; }
    public required decimal Payouts { get; init; }

    public decimal NetPutIn => MoneyIn - MoneyOut;
    public decimal Earned => Value - Start - NetPutIn;
    public decimal PriceChange => Earned - Payouts;

    public string FormattedStart => Fmt.Money(Start);
    public string StartHtml => Fmt.Acct(Start);
    public string NetPutInHtml => Fmt.Acct(NetPutIn);
    public string ValueHtml => Fmt.Acct(Value);
    public string EarnedHtml => Fmt.Acct(Earned);
    public string PayoutsHtml => Fmt.Acct(Payouts);
    public string PriceChangeHtml => Fmt.Acct(PriceChange);
    public string FormattedNetPutIn => Fmt.Money(NetPutIn);
    public string FormattedValue => Fmt.Money(Value);
    public string FormattedEarned => Fmt.Signed(Earned);
    public string FormattedPayouts => Fmt.Signed(Payouts);
    public string FormattedPriceChange => Fmt.Signed(PriceChange);
    public string FormattedPercent => Fmt.Percent(Earned, Start + NetPutIn);
    public string EarnedClass => Fmt.Class(Earned);
    public string PriceChangeClass => Fmt.Class(PriceChange);
}

public class PayoutYear
{
    public required int Year { get; init; }
    public required decimal Amount { get; init; }
    public string FormattedAmount => Fmt.Money(Amount);
}

public class EarningsSummary
{
    public required EarningsRow Total { get; init; }
    public required IReadOnlyList<EarningsRow> Owners { get; init; }
    public required IReadOnlyList<PayoutYear> PayoutsByYear { get; init; }
    /// <summary>Start of the period, or null for everything since tracking began.</summary>
    public DateOnly? From { get; init; }
    public required DateOnly To { get; init; }
    /// <summary>When tracking began (the opening balances), used to describe an "all time" period.</summary>
    public DateOnly? TrackingStarted { get; init; }

    public bool HasStart => From != null;
    public string PeriodLabel => From != null
        ? $"{From.Value:MMM d, yyyy} to {To:MMM d, yyyy}"
        : TrackingStarted != null ? $"since {TrackingStarted.Value:MMM d, yyyy}" : $"through {To:MMM d, yyyy}";
    public string FormattedEnd => To.ToString("MMM d, yyyy");
    public string FormattedEndShort => To.ToString("MMM d");
    public string FormattedFromDay => From?.AddDays(-1).ToString("MMM d, yyyy") ?? "";
}

/// <summary>All funds under one parent account (e.g. "Matt IRA").</summary>
public class OwnerGroup
{
    public required string Name { get; init; }
    public required string FullName { get; init; }
    public required IReadOnlyList<FundRow> Funds { get; init; }

    public decimal Paid => Funds.Sum(f => f.Paid);
    public decimal MarketValue => Funds.Sum(f => f.MarketValue);
    public decimal Change => MarketValue - Paid;
    public string FormattedPaid => Fmt.Money(Paid);
    public string FormattedMarketValue => Fmt.Money(MarketValue);
    public string FormattedChange => Fmt.Signed(Change);
    public string PaidHtml => Fmt.Acct(Paid);
    public string MarketValueHtml => Fmt.Acct(MarketValue);
    public string ChangeHtml => Fmt.Acct(Change);
    public string FormattedChangePercent => Fmt.Percent(Change, Paid);
    public string ChangeClass => Fmt.Class(Change);
}

public class FundRow
{
    public required string Name { get; init; }
    public required string Symbol { get; init; }
    public required decimal Shares { get; init; }
    /// <summary>What the shares you hold cost, including reinvested payouts.</summary>
    public required decimal Paid { get; init; }
    public LatestPrice? Price { get; init; }
    public required IReadOnlyList<LotRow> Lots { get; init; }

    public decimal MarketValue => Price == null ? Paid : Shares * Price.Price;
    public decimal Change => MarketValue - Paid;
    public bool HasEstimatedBasis => Lots.Any(l => l.BasisEstimated);
    public bool MissingPrice => Price == null;

    public string FormattedShares => Shares.ToString("N3", CultureInfo.InvariantCulture);
    public string FormattedPaid => Fmt.Money(Paid);
    public string FormattedPaidPerShare => Fmt.PerShare(Paid, Shares);
    public string FormattedPrice => Price == null ? "no price" : Price.Price.ToString("0.00##", CultureInfo.InvariantCulture);
    public string FormattedMarketValue => Fmt.Money(MarketValue);
    public string FormattedChange => Fmt.Signed(Change);
    public string PaidPerShareHtml => Fmt.AcctPerShare(Paid, Shares);
    public string PriceHtml => Price == null ? "no price" : Fmt.Acct(Price.Price, format: "#,##0.00##");
    public string PaidHtml => Fmt.Acct(Paid);
    public string MarketValueHtml => Fmt.Acct(MarketValue);
    public string ChangeHtml => Fmt.Acct(Change);
    public string FormattedChangePercent => Fmt.Percent(Change, Paid);
    public string ChangeClass => Fmt.Class(Change);
}

public class LotRow
{
    public required DateOnly Acquired { get; init; }
    public required decimal Shares { get; init; }
    public required decimal Paid { get; init; }
    public required decimal MarketValue { get; init; }
    public required LotOrigin Origin { get; init; }
    public required bool BasisEstimated { get; init; }

    public decimal Change => MarketValue - Paid;
    public string FormattedChange => Fmt.Signed(Change);
    public string PaidPerShareHtml => Fmt.AcctPerShare(Paid, Shares);
    public string PaidHtml => Fmt.Acct(Paid);
    public string MarketValueHtml => Fmt.Acct(MarketValue);
    public string ChangeHtml => Fmt.Acct(Change);
    public string FormattedChangePercent => Fmt.Percent(Change, Paid);
    public string ChangeClass => Fmt.Class(Change);
    public string FormattedAcquired => Acquired.ToString("yyyy-MM-dd");
    public string FormattedShares => Shares.ToString("N3", CultureInfo.InvariantCulture);
    public string FormattedPaidPerShare => Fmt.PerShare(Paid, Shares);
    public string FormattedPaid => Fmt.Money(Paid);
    public string FormattedMarketValue => Fmt.Money(MarketValue);
    public string OriginLabel => Origin switch
    {
        LotOrigin.Reinvest => "Payout reinvested",
        LotOrigin.OpeningBalance => "Opening balance",
        LotOrigin.Conversion => "Converted from another fund",
        _ => "Money put in",
    };
}

internal static class Fmt
{
    public static string Money(decimal v) => v.ToString("C", CultureInfo.GetCultureInfo("en-US"));

    public static string Signed(decimal v) =>
        (v < 0 ? "-" : v > 0 ? "+" : "") + Math.Abs(v).ToString("C", CultureInfo.GetCultureInfo("en-US"));

    public static string Percent(decimal gain, decimal basis) =>
        basis <= 0 ? "" : (gain / basis).ToString("+0.0%;-0.0%;0.0%", CultureInfo.InvariantCulture);

    /// <summary>
    /// Accounting-style cell content, like Excel's Accounting format: the $ sits at the left edge of the cell, the number at
    /// the right, and negatives are in parentheses. Positives get an invisible ")" so the decimals line up.
    /// Only digits and punctuation go in, so it's safe to emit unescaped.
    /// </summary>
    public static string Acct(decimal v, string format = "#,##0.00")
    {
        var number = Math.Abs(v).ToString(format, CultureInfo.InvariantCulture);
        // A tiny negative that rounds to zero shouldn't show as (0.00)
        var negative = v < 0 && number.Any(c => c is >= '1' and <= '9');
        var amount = negative ? $"({number})" : $"{number}<span class=\"pad\">)</span>";
        return $"<span class=\"acct\"><span class=\"cur\">$</span><span class=\"amt\">{amount}</span></span>";
    }

    public static string AcctPerShare(decimal total, decimal shares) =>
        shares == 0 ? "" : Acct(total / shares, format: "#,##0.00##");

    public static string PerShare(decimal total, decimal shares) =>
        shares == 0 ? "" : (total / shares).ToString("0.00##", CultureInfo.InvariantCulture);

    /// <summary>Colors by the amount as displayed, so a -$0.0001 that shows as 0.00 isn't red.</summary>
    public static string Class(decimal v)
    {
        var shown = Math.Round(v, 2);
        return shown < 0 ? "neg" : shown > 0 ? "pos" : "";
    }
}
