using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using GnuCashUtils.Reporting.Shared;
using MediatR;

namespace GnuCashUtils.Reporting.CashFlowReport;

/// <param name="AccountGuids">The income, expense, asset and liability accounts to include.</param>
/// <param name="GroupByCategory">Fold sub-accounts into their category, e.g. Food:Groceries into Food.</param>
/// <param name="CardsPaidInFull">
/// Count credit cards as part of the bank account that pays them, instead of as debt. Otherwise paying last month's
/// bill looks like paying down debt whenever it is bigger than this month's charges.
/// </param>
/// <param name="Open">Render to a temp file and open it. Tests pass false and just use the returned data.</param>
public record ExecuteCashFlowReport(DateOnly From, DateOnly To, IReadOnlyList<string> AccountGuids, bool GroupByCategory = true,
    bool CardsPaidInFull = true, bool Open = true)
    : IRequest<CashFlowData>;

public class ExecuteCashFlowReportHandler(IDbConnectionFactory db) : IRequestHandler<ExecuteCashFlowReport, CashFlowData>
{
    /// <summary>The GnuCash account types the report can include, and what each counts as.</summary>
    public static readonly IReadOnlyDictionary<string, CashFlowKind> Kinds = new Dictionary<string, CashFlowKind>
    {
        ["INCOME"] = CashFlowKind.Income,
        ["EXPENSE"] = CashFlowKind.Expense,
        ["ASSET"] = CashFlowKind.Asset,
        ["BANK"] = CashFlowKind.Asset,
        ["CASH"] = CashFlowKind.Asset,
        ["STOCK"] = CashFlowKind.Asset,
        ["MUTUAL"] = CashFlowKind.Asset,
        ["RECEIVABLE"] = CashFlowKind.Asset,
        ["LIABILITY"] = CashFlowKind.Liability,
        ["CREDIT"] = CashFlowKind.Liability,
        ["PAYABLE"] = CashFlowKind.Liability,
    };

    public async Task<CashFlowData> Handle(ExecuteCashFlowReport request, CancellationToken cancellationToken)
    {
        var flows = await Task.Run(() => Load(db, request), cancellationToken);
        var data = CashFlowBuilder.Build(flows, request.From, request.To, request.GroupByCategory);

        if (request.Open)
            HtmlReport.Open("CashFlowReport", "CashFlowReportTemplate.html.hbs", CashFlowReportPage.From(data, request.CardsPaidInFull));

        return data;
    }

    /// <summary>What each chosen account did in the period.</summary>
    public static List<AccountFlow> Load(IDbConnectionFactory db, ExecuteCashFlowReport request)
    {
        if (request.AccountGuids.Count == 0) return [];

        var accounts = FetchReportAccountsHandler.Load(db, Kinds.Keys.ToList())
            .Where(a => request.AccountGuids.Contains(a.Guid))
            .ToDictionary(a => a.Guid);

        using var connection = db.GetConnection();
        // post_date is stored as 'yyyy-MM-dd HH:mm:ss', so comparing against plain dates works as text
        var rows = connection.Query<SplitRow>(
            @"select s.account_guid, s.value_num, s.value_denom
              from splits s
              join transactions t on t.guid = s.tx_guid
              where s.account_guid in @guids and t.post_date >= @start and t.post_date < @endExclusive",
            new
            {
                guids = accounts.Keys.ToList(),
                start = request.From.ToString("yyyy-MM-dd"),
                endExclusive = request.To.AddDays(1).ToString("yyyy-MM-dd"),
            });

        var payers = request.CardsPaidInFull ? CardPayers(connection) : [];

        return rows
            // A card whose payer wasn't selected is left alone: there is no account to count it in
            .GroupBy(r => payers.TryGetValue(r.AccountGuid, out var payer) && accounts.ContainsKey(payer) ? payer : r.AccountGuid)
            .Select(g =>
            {
                var account = accounts[g.Key];
                return new AccountFlow(account.FullName, Kinds[account.AccountType], g.Sum(r => r.ValueNum / r.ValueDenom));
            })
            .ToList();
    }

    /// <summary>
    /// The bank account that pays each credit card: the one that has sent it the most money, over the whole book so it
    /// doesn't depend on a payment falling inside the period. Cards never paid from a bank account are missing.
    /// </summary>
    private static Dictionary<string, string> CardPayers(IDbConnection connection) =>
        connection.Query<PayerRow>(
                @"select card.guid as card_guid, bank.guid as bank_guid
                  from accounts card
                  join splits cs on cs.account_guid = card.guid and cs.value_num > 0
                  join splits bs on bs.tx_guid = cs.tx_guid and bs.value_num < 0
                  join accounts bank on bank.guid = bs.account_guid and bank.account_type in ('BANK', 'CASH')
                  where card.account_type = 'CREDIT'
                  group by card.guid, bank.guid
                  order by sum(1.0 * bs.value_num / bs.value_denom), bank.guid")
            .GroupBy(r => r.CardGuid)
            .ToDictionary(g => g.Key, g => g.First().BankGuid);

    private class PayerRow
    {
        public string CardGuid { get; set; } = "";
        public string BankGuid { get; set; } = "";
    }

    private class SplitRow
    {
        public string AccountGuid { get; set; } = "";
        public decimal ValueNum { get; set; }
        public decimal ValueDenom { get; set; }
    }
}

/// <summary>Pre-formatted values for the HTML template.</summary>
public class CashFlowReportPage
{
    public required string Period { get; init; }
    public required string Income { get; init; }
    public required string Expenses { get; init; }
    public required string LeftOver { get; init; }
    public required string LeftOverClass { get; init; }
    /// <summary>E.g. "18%", or a dash when there was no income.</summary>
    public required string SavingsRate { get; init; }
    public required bool IsEmpty { get; init; }
    public required IReadOnlyList<TableRow> MoneyIn { get; init; }
    public required IReadOnlyList<TableRow> MoneyOut { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }
    public bool HasNotes => Notes.Count > 0;
    /// <summary>Data for the d3 diagram, as JSON that is safe to put inside a script tag.</summary>
    public required string ChartJson { get; init; }

    public record TableRow(string Name, string Color, string Amount, string Share);

    private static readonly IReadOnlyDictionary<string, string> Colors = new Dictionary<string, string>
    {
        ["income"] = "#43A047",
        ["expense"] = "#E53935",
        ["savings"] = "#1976D2",
        ["debt"] = "#8E24AA",
        ["hub"] = "#546E7A",
        ["other"] = "#9E9E9E",
    };

    public static string ColorFor(string kind) => Colors.GetValueOrDefault(kind, Colors["other"]);

    public static CashFlowReportPage From(CashFlowData d, bool cardsPaidInFull = true)
    {
        string Share(decimal amount) => d.MoneyIn > 0
            ? (amount / d.MoneyIn).ToString("P1", CultureInfo.GetCultureInfo("en-US"))
            : "";

        var notes = new List<string>();
        if (d.IsEmpty)
            notes.Add("No money moved in the selected accounts in this period.");
        if (d.Destinations.Any(x => x.Group == FlowGroup.Other) || d.Sources.Any(x => x.Label == CashFlowBuilder.OtherLabel))
            notes.Add($"\"{CashFlowBuilder.OtherLabel}\" is money that moved through accounts you did not select (or opening balances), so the two sides balance.");
        if (cardsPaidInFull)
            notes.Add("Credit cards count as part of the bank account that pays them: spending shows when it is charged, and paying the bill is not shown.");
        notes.Add("Savings and investments count money put in, not changes in market value.");

        return new CashFlowReportPage
        {
            Period = ReportFormat.Period(d.From, d.To),
            Income = ReportFormat.Money(d.Income, 0),
            Expenses = ReportFormat.Money(d.Expenses, 0),
            LeftOver = ReportFormat.Money(d.LeftOver, 0),
            LeftOverClass = d.LeftOver < 0 ? "up" : "down",
            SavingsRate = d.SavingsRate is { } rate ? rate.ToString("P0", CultureInfo.GetCultureInfo("en-US")) : "\u2014",
            IsEmpty = d.IsEmpty,
            MoneyIn = d.Sources.Select(s => new TableRow(s.Label, ColorFor(s.Kind), ReportFormat.Money(s.Amount), Share(s.Amount))).ToList(),
            MoneyOut = d.Destinations.Select(s => new TableRow(s.Label, ColorFor(s.Kind), ReportFormat.Money(s.Amount), Share(s.Amount))).ToList(),
            Notes = notes,
            ChartJson = ChartData(d),
        };
    }

    private record ChartNode(string Id, string Label, string Color);
    private record ChartLink(string Source, string Target, decimal Value);

    public static string ChartData(CashFlowData d) => JsonSerializer.Serialize(new
    {
        total = Math.Round(d.MoneyIn, 2),
        nodes = d.Nodes.Select(n => new ChartNode(n.Id, n.Label, ColorFor(n.Kind))),
        links = d.Links.Select(l => new ChartLink(l.Source, l.Target, Math.Round(l.Value, 2))),
    }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
}
