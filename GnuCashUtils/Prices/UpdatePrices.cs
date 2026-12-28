using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediatR;

namespace GnuCashUtils.Prices;

/// <summary>
/// Non-interactive price update: load held commodities, fetch quotes, save them. Used by the CLI.
/// </summary>
/// <param name="IncludeZeroShares">Also update commodities with no shares held.</param>
/// <param name="DryRun">Fetch quotes but don't write anything.</param>
public record UpdatePrices(bool IncludeZeroShares = false, bool DryRun = false) : IRequest<UpdatePricesResult>;

public record PriceUpdate(
    string Symbol,
    string Name,
    decimal? OldPrice,
    DateOnly? OldDate,
    decimal? NewPrice,
    DateOnly? NewDate)
{
    public decimal? Change => NewPrice is { } p && OldPrice is > 0 ? (p - OldPrice.Value) / OldPrice.Value : null;
}

public record UpdatePricesResult(IReadOnlyList<PriceUpdate> Updates, int Inserted, int Skipped, bool DryRun)
{
    public IReadOnlyList<string> MissingSymbols =>
        Updates.Where(u => u.NewPrice == null).Select(u => u.Symbol).ToList();
}

public class UpdatePricesHandler(IMediator mediator) : IRequestHandler<UpdatePrices, UpdatePricesResult>
{
    public async Task<UpdatePricesResult> Handle(UpdatePrices request, CancellationToken cancellationToken)
    {
        // Fail before spending API calls if we won't be able to save. SavePrices checks again in case
        // GnuCash was opened in the meantime.
        if (!request.DryRun)
            await mediator.Send(new CheckFileLock(), cancellationToken);

        var commodities = (await mediator.Send(new FetchCommodities(), cancellationToken))
            .Where(c => c.QuoteEnabled) // funds without online quotes are priced by hand in the GUI
            .Where(c => request.IncludeZeroShares || c.Shares != 0)
            .ToList();

        if (commodities.Count == 0)
            return new UpdatePricesResult([], 0, 0, request.DryRun);

        var quotes = QuoteMatcher.BySymbol(
            await mediator.Send(new FetchQuotes(commodities.Select(c => c.Symbol).ToList()), cancellationToken));

        var updates = commodities.Select(c =>
        {
            quotes.TryGetValue(c.Symbol, out var q);
            return new PriceUpdate(c.Symbol, c.Name, c.LastPrice, c.LastPriceDate, q?.Price, q?.Date);
        }).ToList();

        if (request.DryRun)
            return new UpdatePricesResult(updates, 0, 0, DryRun: true);

        var newPrices = commodities
            .Where(c => quotes.ContainsKey(c.Symbol))
            .Select(c => new NewPrice(c.CommodityGuid, c.CurrencyGuid, quotes[c.Symbol].Date, quotes[c.Symbol].Price))
            .ToList();

        var saved = newPrices.Count > 0
            ? await mediator.Send(new SavePrices(newPrices), cancellationToken)
            : new SavePricesResult(0, 0);

        return new UpdatePricesResult(updates, saved.Inserted, saved.Skipped, DryRun: false);
    }
}
