using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GnuCashUtils.Prices;

/// <summary>
/// Placeholder <see cref="IStockFetcher"/> that makes up deterministic prices so the UI can be
/// built and exercised without an API key. Each symbol gets a stable base price derived from
/// its letters, nudged slightly per day.
/// </summary>
public class DummyStockFetcher : IStockFetcher
{
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _latency;

    public DummyStockFetcher() : this(TimeProvider.System, TimeSpan.FromMilliseconds(400))
    {
    }

    public DummyStockFetcher(TimeProvider timeProvider, TimeSpan latency)
    {
        _timeProvider = timeProvider;
        _latency = latency;
    }

    public async Task<IReadOnlyList<StockQuote>> GetLatestQuotes(IReadOnlyCollection<string> symbols,
        CancellationToken cancellationToken)
    {
        if (_latency > TimeSpan.Zero)
            await Task.Delay(_latency, cancellationToken);

        var date = LastTradingDay(DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime));
        return symbols.Select(s => new StockQuote(s, date, PriceFor(s, date))).ToList();
    }

    public static DateOnly LastTradingDay(DateOnly today) => today.DayOfWeek switch
    {
        DayOfWeek.Saturday => today.AddDays(-1),
        DayOfWeek.Sunday => today.AddDays(-2),
        _ => today
    };

    public static decimal PriceFor(string symbol, DateOnly date)
    {
        // string.GetHashCode is randomized per process, so roll a stable hash instead
        var hash = symbol.Aggregate(17, (acc, c) => unchecked(acc * 31 + c));
        var basePrice = 5m + Math.Abs(hash % 9500) / 100m; // $5.00 - $99.99
        var wiggle = 1m + (date.DayNumber % 7 - 3) / 200m; // +/- 1.5%
        return Math.Round(basePrice * wiggle, 2);
    }
}
