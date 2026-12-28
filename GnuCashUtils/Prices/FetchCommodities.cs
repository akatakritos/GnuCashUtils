using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using GnuCashUtils.Core;
using MediatR;

namespace GnuCashUtils.Prices;

/// <summary>
/// A non-currency commodity (stock, mutual fund) along with how much is held and its most recent price.
/// </summary>
public record CommodityPriceInfo(
    string CommodityGuid,
    string Namespace,
    string Symbol,
    string Name,
    decimal Shares,
    string CurrencyGuid,
    decimal? LastPrice,
    DateOnly? LastPriceDate,
    bool QuoteEnabled = true);

public record FetchCommodities : IRequest<List<CommodityPriceInfo>>;

public class FetchCommoditiesHandler(IDbConnectionFactory dbConnectionFactory)
    : IRequestHandler<FetchCommodities, List<CommodityPriceInfo>>
{
    public Task<List<CommodityPriceInfo>> Handle(FetchCommodities request, CancellationToken cancellationToken)
    {
        using var connection = dbConnectionFactory.GetConnection();

        var commodities = connection.Query<CommodityDto>(
            """
            select c.guid, c.namespace, c.mnemonic, c.fullname, c.quote_flag,
                   lp.currency_guid, lp.date as last_price_date, lp.value_num, lp.value_denom
            from commodities c
            left join prices lp on lp.guid = (select p.guid from prices p
                                              where p.commodity_guid = c.guid
                                              order by p.date desc, p.guid desc limit 1)
            where c.namespace not in ('CURRENCY', 'template')
            order by c.mnemonic
            """).AsList();

        cancellationToken.ThrowIfCancellationRequested();

        // Sum per denominator in SQL and combine in C# so share counts stay exact decimals
        var shares = connection.Query<ShareDto>(
                """
                select a.commodity_guid, s.quantity_denom, sum(s.quantity_num) as quantity_num
                from splits s
                join accounts a on a.guid = s.account_guid
                group by a.commodity_guid, s.quantity_denom
                """)
            .GroupBy(x => x.CommodityGuid)
            .ToDictionary(g => g.Key, g => g.Sum(x => PriceFraction.ToDecimal(x.QuantityNum, x.QuantityDenom)));

        var defaultCurrency = connection.ExecuteScalar<string?>(
            """
            select coalesce(
                (select currency_guid from prices group by currency_guid order by count(*) desc limit 1),
                (select guid from commodities where namespace = 'CURRENCY' and mnemonic = 'USD'))
            """) ?? "";

        var result = commodities.Select(c => new CommodityPriceInfo(
            c.Guid,
            c.Namespace,
            c.Mnemonic,
            c.Fullname ?? c.Mnemonic,
            shares.GetValueOrDefault(c.Guid),
            c.CurrencyGuid ?? defaultCurrency,
            c.LastPriceDate == null ? null : PriceFraction.ToDecimal(c.ValueNum, c.ValueDenom),
            c.LastPriceDate == null ? null : PriceFraction.FromGnuCashDate(c.LastPriceDate),
            c.QuoteFlag != 0
        )).ToList();

        return Task.FromResult(result);
    }

    private class CommodityDto
    {
        public string Guid { get; set; } = "";
        public string Namespace { get; set; } = "";
        public string Mnemonic { get; set; } = "";
        public string? Fullname { get; set; }
        public long QuoteFlag { get; set; }
        public string? CurrencyGuid { get; set; }
        public string? LastPriceDate { get; set; }
        public long ValueNum { get; set; }
        public long ValueDenom { get; set; }
    }

    private class ShareDto
    {
        public string CommodityGuid { get; set; } = "";
        public long QuantityDenom { get; set; }
        public long QuantityNum { get; set; }
    }
}
