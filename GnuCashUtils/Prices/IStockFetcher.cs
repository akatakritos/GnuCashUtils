using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace GnuCashUtils.Prices;

/// <summary>
/// A closing price for a symbol on a given trading day.
/// </summary>
public record StockQuote(string Symbol, DateOnly Date, decimal Price);

/// <summary>
/// Source of stock / mutual fund prices (Tiingo, Twelve Data, etc).
/// </summary>
public interface IStockFetcher
{
    /// <summary>
    /// Fetches the most recent closing price for each symbol. Symbols the provider
    /// doesn't recognize are omitted from the result rather than throwing.
    /// </summary>
    Task<IReadOnlyList<StockQuote>> GetLatestQuotes(IReadOnlyCollection<string> symbols,
        CancellationToken cancellationToken);
}
