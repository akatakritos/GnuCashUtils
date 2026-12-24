using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GnuCashUtils.Core;
using Serilog;
using Serilog.Events;
using SerilogTimings.Extensions;

namespace GnuCashUtils.Prices;

/// <summary>
/// <see cref="IStockFetcher"/> backed by Tiingo's end-of-day API (stocks, ETFs and mutual funds).
/// The key comes from <c>api.tiingo.api_key</c> in config.yml and is read on every call, so edits take
/// effect without a restart.
/// </summary>
public class TiingoStockFetcher(HttpClient http, IConfigService config) : IStockFetcher
{
    public static readonly Uri BaseAddress = new("https://api.tiingo.com/");
    private const int MaxParallelRequests = 4;
    private static readonly ILogger _log = Log.ForContext<TiingoStockFetcher>();

    public async Task<IReadOnlyList<StockQuote>> GetLatestQuotes(IReadOnlyCollection<string> symbols,
        CancellationToken cancellationToken)
    {
        var apiKey = config.CurrentConfig.Api.Tiingo.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("No Tiingo API key. Set api.tiingo.api_key in config.yml.");

        using var gate = new SemaphoreSlim(MaxParallelRequests);
        var tasks = symbols.Distinct().Select(async symbol =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return await GetLatestQuote(symbol, apiKey, cancellationToken);
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        var results = await Task.WhenAll(tasks);
        return results.OfType<StockQuote>().ToList();
    }

    private async Task<StockQuote?> GetLatestQuote(string symbol, string apiKey, CancellationToken ct)
    {
        var url = new Uri(BaseAddress, $"tiingo/daily/{Uri.EscapeDataString(symbol)}/prices");
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Token", apiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // The operation covers the whole call: request, status handling, reading the body and parsing it
        using var op = _log.OperationAt(LogEventLevel.Debug).Begin("GET {Url}", url);
        try
        {
            using var response = await http.SendAsync(request, ct);
            var status = (int)response.StatusCode;

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                op.Complete("StatusCode", status);
                return null; // unknown symbol: omit, per the interface contract
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new InvalidOperationException(
                    $"Tiingo rejected the API key ({status}). Check api.tiingo.api_key in config.yml.");

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException("Tiingo rate limit reached. Try again later.");

            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var quote = ParseLatest(symbol, doc.RootElement);
            op.Complete("StatusCode", status);
            return quote;
        }
        catch (Exception ex)
        {
            op.SetException(ex);
            throw;
        }
    }

    /// <summary>
    /// Parses the response of <c>/tiingo/daily/{ticker}/prices</c>: an array with the latest day's row
    /// (<c>{"date":"2024-01-05T00:00:00.000Z","close":123.45,...}</c>). Returns null if there is no usable row.
    /// </summary>
    public static StockQuote? ParseLatest(string symbol, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
            return null;

        var row = root.EnumerateArray().Last();
        if (!row.TryGetProperty("date", out var dateProp) || !row.TryGetProperty("close", out var closeProp)
            || closeProp.ValueKind != JsonValueKind.Number)
            return null;

        var date = DateTimeOffset.Parse(dateProp.GetString()!, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal);
        return new StockQuote(symbol, DateOnly.FromDateTime(date.UtcDateTime), closeProp.GetDecimal());
    }
}
