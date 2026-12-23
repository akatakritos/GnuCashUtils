using System;
using System.Collections.Generic;
using System.Linq;

namespace GnuCashUtils.Prices;

public static class QuoteMatcher
{
    /// <summary>
    /// Indexes usable quotes by symbol (case-insensitive). Non-positive prices are dropped, and if a
    /// provider returns several quotes for one symbol the most recent wins.
    /// </summary>
    public static Dictionary<string, StockQuote> BySymbol(IEnumerable<StockQuote> quotes) =>
        quotes
            .Where(q => q.Price > 0)
            .GroupBy(q => q.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.MaxBy(q => q.Date)!, StringComparer.OrdinalIgnoreCase);
}
