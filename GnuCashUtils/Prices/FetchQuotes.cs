using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MediatR;

namespace GnuCashUtils.Prices;

public record FetchQuotes(IReadOnlyCollection<string> Symbols) : IRequest<IReadOnlyList<StockQuote>>;

public class FetchQuotesHandler(IStockFetcher stockFetcher) : IRequestHandler<FetchQuotes, IReadOnlyList<StockQuote>>
{
    public Task<IReadOnlyList<StockQuote>> Handle(FetchQuotes request, CancellationToken cancellationToken) =>
        stockFetcher.GetLatestQuotes(request.Symbols, cancellationToken);
}
