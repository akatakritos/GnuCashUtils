using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using HandlebarsDotNet;
using MediatR;

namespace GnuCashUtils.Reporting.InvestmentReport;

/// <param name="From">First day of the period, or null for everything since tracking began.</param>
/// <param name="To">Last day of the period, or null for today.</param>
/// <param name="Open">Render to a temp file and open it. Tests pass false and just use the returned data.</param>
public record ExecuteInvestmentReport(DateOnly? From = null, DateOnly? To = null, bool Open = true) : IRequest<InvestmentReportData>;

public class ExecuteInvestmentReportHandler(IDbConnectionFactory db)
    : IRequestHandler<ExecuteInvestmentReport, InvestmentReportData>
{
    public async Task<InvestmentReportData> Handle(ExecuteInvestmentReport request, CancellationToken cancellationToken)
    {
        var (splits, accounts, prices) = await Task.Run(() => Load(db), cancellationToken);

        var data = InvestmentReportBuilder.Build(splits, accounts, prices, request.From, request.To ?? DateOnly.FromDateTime(DateTime.Today));

        if (request.Open)
        {
            var templatePath = TemplateResolver.Resolve("InvestmentReportTemplate.html.hbs");
            var template = Handlebars.Compile(File.ReadAllText(templatePath));
            var tempFile = Path.Combine(Path.GetTempPath(), $"InvestmentReport_{Guid.NewGuid():N}.html");
            File.WriteAllText(tempFile, template(data));
            Process.Start(new ProcessStartInfo(tempFile) { UseShellExecute = true });
        }

        return data;
    }

    /// <summary>Reads every fund split, fund account and price. Shared by the reports that work from this data.</summary>
    public static (List<FundSplit>, List<FundAccount>, PriceBook) Load(IDbConnectionFactory db)
    {
        using var connection = db.GetConnection();

        var accountRows = connection.Query<AccountRow>(
            @"with recursive cte as (
                  select a.guid, a.name, a.name as full_name, a.parent_guid, a.account_type, a.commodity_guid
                  from accounts a join accounts p on a.parent_guid = p.guid and p.account_type = 'ROOT'
                  union all
                  select a.guid, a.name, cte.full_name || ':' || a.name, a.parent_guid, a.account_type, a.commodity_guid
                  from accounts a join cte on a.parent_guid = cte.guid)
              select cte.guid, cte.name, cte.full_name, cte.parent_guid, cte.account_type, c.mnemonic as symbol
              from cte left join commodities c on c.guid = cte.commodity_guid").ToList();
        var byGuid = accountRows.ToDictionary(a => a.Guid);

        var funds = accountRows
            .Where(a => a.AccountType is "MUTUAL" or "STOCK")
            .Select(a =>
            {
                byGuid.TryGetValue(a.ParentGuid, out var parent);
                return new FundAccount(a.Guid, a.Name, a.FullName, parent?.FullName ?? "", parent?.Name ?? "", a.Symbol ?? "");
            }).ToList();

        var rows = connection.Query<SplitRow>(
            @"select t.guid as tx_guid, t.post_date, t.description, s.account_guid,
                     s.quantity_num, s.quantity_denom, s.value_num, s.value_denom,
                     exists (select 1 from splits o join accounts oa on oa.guid = o.account_guid
                             where o.tx_guid = t.guid and oa.account_type = 'EQUITY') as has_equity,
                     (select group_concat(oa.name, '|') from splits o join accounts oa on oa.guid = o.account_guid
                      where o.tx_guid = t.guid and oa.account_type = 'INCOME') as income_names
              from splits s
              join accounts a on a.guid = s.account_guid and a.account_type in ('MUTUAL', 'STOCK')
              join transactions t on t.guid = s.tx_guid
              where s.quantity_num <> 0").ToList();

        var splits = rows.Select(r => new FundSplit(
            r.TxGuid,
            DateOnly.FromDateTime(DateTime.Parse(r.PostDate)),
            r.Description,
            r.AccountGuid,
            r.QuantityNum / r.QuantityDenom,
            r.ValueNum / r.ValueDenom,
            ClassifyOrigin(r.HasEquity != 0, r.IncomeNames))).ToList();

        // Full price history so holdings can be valued at any date. Zero or negative prices (a bad manual entry)
        // are skipped so they can't value a fund at $0. Dates are stored as 'yyyy-MM-dd HH:mm:ss'
        var priceRows = connection.Query<PriceRow>(
            @"select c.mnemonic as symbol, p.date, p.value_num, p.value_denom
              from prices p
              join commodities c on c.guid = p.commodity_guid
              where p.value_num > 0 and p.value_denom > 0
              order by p.date");
        var prices = new PriceBook(priceRows.Select(p =>
            (p.Symbol, new LatestPrice(p.ValueNum / p.ValueDenom, DateOnly.FromDateTime(DateTime.Parse(p.Date))))));

        return (splits, funds, prices);
    }

    /// <summary>
    /// A purchase paid for by an income account is a reinvested payout only if that account is a dividend or capital gain
    /// account. Other income accounts (e.g. an employer contribution booked as income) are money put in.
    /// </summary>
    public static LotOrigin ClassifyOrigin(bool hasEquitySplit, string? incomeAccountNames)
    {
        if (hasEquitySplit) return LotOrigin.OpeningBalance;
        if (string.IsNullOrEmpty(incomeAccountNames)) return LotOrigin.Purchase;

        var isPayout = incomeAccountNames.Split('|').Any(n =>
            n.Contains("dividend", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("gain", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("distribution", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("interest", StringComparison.OrdinalIgnoreCase));
        return isPayout ? LotOrigin.Reinvest : LotOrigin.Purchase;
    }

    private class AccountRow
    {
        public string Guid { get; set; } = "";
        public string Name { get; set; } = "";
        public string FullName { get; set; } = "";
        public string ParentGuid { get; set; } = "";
        public string AccountType { get; set; } = "";
        public string? Symbol { get; set; }
    }

    private class SplitRow
    {
        public string TxGuid { get; set; } = "";
        public string PostDate { get; set; } = "";
        public string Description { get; set; } = "";
        public string AccountGuid { get; set; } = "";
        public decimal QuantityNum { get; set; }
        public decimal QuantityDenom { get; set; }
        public decimal ValueNum { get; set; }
        public decimal ValueDenom { get; set; }
        public long HasEquity { get; set; }
        public string? IncomeNames { get; set; }
    }

    private class PriceRow
    {
        public string Symbol { get; set; } = "";
        public string Date { get; set; } = "";
        public decimal ValueNum { get; set; }
        public decimal ValueDenom { get; set; }
    }
}
