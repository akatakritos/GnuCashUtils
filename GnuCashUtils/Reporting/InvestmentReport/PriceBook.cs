using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Reporting.InvestmentReport;

/// <summary>Price history per commodity symbol, so holdings can be valued at any past date.</summary>
public class PriceBook
{
    private readonly Dictionary<string, List<LatestPrice>> _bySymbol;

    public PriceBook(IEnumerable<(string Symbol, LatestPrice Price)> prices)
    {
        _bySymbol = prices
            .GroupBy(p => p.Symbol)
            .ToDictionary(g => g.Key, g => g.Select(p => p.Price).OrderBy(p => p.Date).ToList());
    }

    public static PriceBook Empty { get; } = new([]);

    /// <summary>The most recent price on or before <paramref name="date"/>, or null if there isn't one.</summary>
    public LatestPrice? At(string symbol, DateOnly date)
    {
        if (!_bySymbol.TryGetValue(symbol, out var list)) return null;

        // Prices are sorted ascending. When several share a date the last one entered wins
        for (var i = list.Count - 1; i >= 0; i--)
            if (list[i].Date <= date)
                return list[i];
        return null;
    }
}
